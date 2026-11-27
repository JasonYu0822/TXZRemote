using TXZRemote.Core.Domain;
using TXZRemote.Infrastructure.Devices;
using TXZRemote.Infrastructure.Tests;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Devices;

public sealed class DeviceRefreshServiceTests
{
    [Fact]
    public async Task PollOnceRefreshesDevicesAndScreenStateImmediately()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => args[0] == "devices"
                ? FakeAdbRunner.Success(
                    "List of devices attached\n" +
                    "adb-phone device product:phone model:Phone device:phone transport_id:1\n")
                : FakeAdbRunner.Success("mWakefulness=Asleep")
        };
        var service = new DeviceRefreshService(fake);
        var changes = new List<DeviceRefreshSnapshot>();
        service.Changed += changes.Add;

        var snapshot = await service.PollOnceAsync();

        Assert.Equal(TimeSpan.FromSeconds(4), DeviceRefreshOptions.Default.PollInterval);
        var device = Assert.Single(snapshot.Devices);
        Assert.Equal("adb-phone", device.Serial);
        Assert.Equal("adb-phone", snapshot.SelectedSerial);
        Assert.Equal("phone|Phone", snapshot.SelectedStableKey);
        Assert.Equal("adb-phone", snapshot.TargetSerial);
        Assert.Equal(DeviceScreenState.ScreenOff, snapshot.ScreenState);
        Assert.Equal("adb-phone", snapshot.ScreenStateSerial);
        Assert.False(snapshot.AdbMissing);
        Assert.Single(changes);

        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal(
            new[] { "devices", "-l" },
            fake.Calls[0].Args);
        Assert.Equal(TimeSpan.FromSeconds(15), fake.Calls[0].Timeout);
        Assert.Equal(
            new[] { "-s", "adb-phone", "shell", "dumpsys", "window" },
            fake.Calls[1].Args);
        Assert.Equal(TimeSpan.FromSeconds(5), fake.Calls[1].Timeout);
    }

    [Fact]
    public async Task ScreenFailurePreservesPreviousStateForSameSerial()
    {
        var screenCalls = 0;
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args[0] == "devices")
                {
                    return FakeAdbRunner.Success(
                        "List of devices attached\n" +
                        "adb-phone device product:phone model:Phone device:phone transport_id:1\n");
                }

                screenCalls += 1;
                return screenCalls == 1
                    ? FakeAdbRunner.Success("mIsScreenOn=true")
                    : FakeAdbRunner.Failure("screen query failed");
            }
        };
        var service = new DeviceRefreshService(fake);

        var first = await service.PollOnceAsync();
        Assert.Equal(DeviceScreenState.Unlocked, first.ScreenState);

        var second = await service.PollOnceAsync();
        Assert.Equal(DeviceScreenState.Unlocked, second.ScreenState);
        Assert.Equal("adb-phone", second.ScreenStateSerial);
    }

    [Fact]
    public async Task ReconcilesStableKeyBeforeAutoSelection()
    {
        var serial = "adb-old._adb-tls-connect._tcp";
        var fake = new FakeAdbRunner
        {
            Handler = args => args[0] == "devices"
                ? FakeAdbRunner.Success(
                    "List of devices attached\n" +
                    $"{serial} device product:phone model:Phone device:phone transport_id:1\n")
                : FakeAdbRunner.Success("")
        };
        var service = new DeviceRefreshService(fake);

        await service.PollOnceAsync();
        Assert.Equal(serial, service.SelectedSerial);
        Assert.Equal("phone|Phone", service.SelectedStableKey);

        serial = "adb-new._adb-tls-connect._tcp";
        var snapshot = await service.PollOnceAsync();

        Assert.Equal("adb-new._adb-tls-connect._tcp", snapshot.SelectedSerial);
        Assert.Equal("phone|Phone", snapshot.SelectedStableKey);
    }

    [Fact]
    public async Task FixedSelectionSuppressesAutoSelect()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => args[0] == "devices"
                ? FakeAdbRunner.Success(
                    "List of devices attached\n" +
                    "adb-phone device product:phone model:Phone device:phone transport_id:1\n")
                : FakeAdbRunner.Success("")
        };
        var service = new DeviceRefreshService(fake);
        service.SetSelectionContext(null, selectionIsFixed: true);

        var snapshot = await service.PollOnceAsync();

        Assert.Null(snapshot.SelectedSerial);
        Assert.Null(snapshot.SelectedStableKey);
        Assert.Equal("adb-phone", Assert.Single(snapshot.Devices).Serial);
    }

    [Fact]
    public async Task MissingAdbClearsDevicesAndScreenStateWithoutCallingRunner()
    {
        var fake = new FakeAdbRunner { BinaryPath = null };
        var service = new DeviceRefreshService(fake);

        var snapshot = await service.PollOnceAsync();

        Assert.Empty(snapshot.Devices);
        Assert.Null(snapshot.SelectedSerial);
        Assert.Null(snapshot.TargetSerial);
        Assert.Equal(DeviceScreenState.Unknown, snapshot.ScreenState);
        Assert.True(snapshot.AdbMissing);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task ScreenFailureAfterChangingSerialResetsState()
    {
        var deviceLine = "adb-a device product:phone model:Phone device:phone transport_id:1\n";
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args[0] == "devices")
                {
                    return FakeAdbRunner.Success(
                        "List of devices attached\n" + deviceLine);
                }

                return FakeAdbRunner.Success("mWakefulness=Asleep");
            }
        };
        var service = new DeviceRefreshService(fake);
        await service.PollOnceAsync();
        Assert.Equal(DeviceScreenState.ScreenOff, service.ScreenState);

        deviceLine = "adb-b device product:phone model:Phone device:phone transport_id:2\n";
        fake.Handler = args => args[0] == "devices"
            ? FakeAdbRunner.Success("List of devices attached\n" + deviceLine)
            : FakeAdbRunner.Failure("failed");
        var snapshot = await service.PollOnceAsync();

        Assert.Equal("adb-b", snapshot.SelectedSerial);
        Assert.Equal(DeviceScreenState.Unknown, snapshot.ScreenState);
        Assert.Equal("adb-b", snapshot.ScreenStateSerial);
    }

    [Fact]
    public async Task StartAndStopAreCancellationSafe()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => FakeAdbRunner.Success(
                args[0] == "devices"
                    ? "List of devices attached\n"
                    : string.Empty)
        };
        var service = new DeviceRefreshService(fake);

        service.Start();
        await service.StopAsync();

        Assert.False(service.IsRefreshing);
    }
}
