using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.DeviceActions;
using TXZRemote.Infrastructure.Tests;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.DeviceActions;

public sealed class MicMuteServiceTests
{
    [Fact]
    public async Task EnablesAppMuteAndPersistsStableKeyRecord()
    {
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        var service = new MicMuteService(
            host,
            new MicMuteServiceOptions
            {
                SaveStates = states => saved = states.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal)
            });

        await service.SetEnabledAsync(true);

        Assert.True(service.Active);
        Assert.Equal(MicMuteMode.App, service.AppliedMode);
        Assert.Equal("device|Model", service.AppliedStableKey);
        var state = Assert.Single(saved);
        Assert.Equal("device|Model", state.Key);
        Assert.Equal(MicMuteMode.App, state.Value.Mode);
        Assert.Equal("ignore", fake.Calls.Single().Args[^1]);
    }

    [Fact]
    public async Task DisableAppMuteUsesDefaultReadbackAndAllowFallback()
    {
        var queryCount = 0;
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args.Contains("get", StringComparer.Ordinal))
                {
                    queryCount += 1;
                    return FakeAdbRunner.Success(
                        queryCount == 1
                            ? "Uid mode: RECORD_AUDIO: ignore\n"
                            : "Uid mode: RECORD_AUDIO: foreground\n");
                }

                return FakeAdbRunner.Success(string.Empty);
            }
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        var service = new MicMuteService(
            host,
            new MicMuteServiceOptions
            {
                SaveStates = states => saved = states.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal)
            });

        await service.SetEnabledAsync(true);
        await service.SetEnabledAsync(false);

        Assert.False(service.Active);
        Assert.Empty(saved);
        Assert.Equal(5, fake.Calls.Count);
        Assert.True(fake.Calls[1].Args.Contains("default", StringComparer.Ordinal));
        Assert.True(fake.Calls[2].Args.Contains("get", StringComparer.Ordinal));
        Assert.True(fake.Calls[3].Args.Contains("allow", StringComparer.Ordinal));
        Assert.True(fake.Calls[4].Args.Contains("get", StringComparer.Ordinal));
        Assert.Contains("default 仍是静音", service.Snapshot().Note ?? string.Empty);
    }

    [Fact]
    public async Task DeviceModeUsesSensorPrivacyAndCanForceDisable()
    {
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        var service = new MicMuteService(
            host,
            new MicMuteServiceOptions
            {
                SaveStates = states => saved = states.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal)
            });

        await service.SetModeAsync(MicMuteMode.Device);
        await service.SetEnabledAsync(true);
        Assert.True(service.Active);
        Assert.True(
            fake.Calls.Single().Args.Contains("sensor_privacy", StringComparer.Ordinal));
        Assert.True(
            fake.Calls.Single().Args.Contains("enable", StringComparer.Ordinal));

        await service.ForceDisableAsync();
        Assert.False(service.Active);
        Assert.Empty(saved);
        Assert.True(fake.Calls[1].Args.Contains("disable", StringComparer.Ordinal));
    }

    [Fact]
    public async Task VirtualMicBlocksEnableBeforeAnyAdbCall()
    {
        var fake = new FakeAdbRunner();
        var host = Host(fake);
        host.VirtualMicActive = true;
        var service = new MicMuteService(host);

        await service.SetEnabledAsync(true);

        Assert.False(service.Active);
        Assert.Contains("虚拟麦克风运行中", service.Error ?? string.Empty);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task LoadPackagesMergesDefaultAndSortsPackages()
    {
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(
                "package:com.z\npackage:com.a\n")
        };
        var host = Host(fake);
        var service = new MicMuteService(host);

        await service.LoadPackagesAsync();

        Assert.Equal(
            new[]
            {
                "com.a",
                "com.txzing.voiceassistant",
                "com.z"
            },
            service.Snapshot().Packages);
        Assert.False(host.Busy);
        Assert.Contains("候选应用", service.Snapshot().PackagesDescription);
        Assert.Equal(
            new[] { "-s", "serial-1", "shell", "pm", "list", "packages" },
            fake.Calls.Single().Args);
    }

    [Fact]
    public async Task FailedRestoreKeepsActiveRecord()
    {
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        var service = new MicMuteService(
            host,
            new MicMuteServiceOptions
            {
                SaveStates = states => saved = states.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal)
            });

        await service.SetEnabledAsync(true);
        fake.Handler = args => args.Contains("default", StringComparer.Ordinal)
            ? FakeAdbRunner.Failure("restore failed")
            : FakeAdbRunner.Success(string.Empty);
        await service.SetEnabledAsync(false);

        Assert.True(service.Active);
        Assert.Single(saved);
        Assert.Contains("收音恢复失败", service.Error ?? string.Empty);
    }

    [Fact]
    public async Task RestoreUsesStableKeyRecordAndForegroundClearsIt()
    {
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(
                "Uid mode: RECORD_AUDIO: foreground\n")
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMicMuteState>(StringComparer.Ordinal);
        var initial = new StoredMicMuteState(
            MicMuteMode.App,
            "com.txzing.voiceassistant",
            "serial-1",
            DateTimeOffset.UtcNow);
        var service = new MicMuteService(
            host,
            new MicMuteServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMicMuteState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = initial
                },
                SaveStates = states => saved = states.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal)
            });

        await service.RestoreForTargetAsync(forceRefresh: true);

        Assert.False(service.Active);
        Assert.Empty(saved);
        Assert.Contains("设备已确认应用未静音", service.Snapshot().Note ?? string.Empty);
    }

    private static DeviceActionTestHost Host(FakeAdbRunner fake)
    {
        var device = new AdbDevice(
            "serial-1",
            "device",
            "product",
            "Model",
            "device",
            "1");
        return new DeviceActionTestHost(fake)
        {
            TargetSerial = device.Serial,
            TargetDevice = device,
            SelectedSerial = device.Serial,
            SelectedStableKey = "device|Model"
        };
    }
}
