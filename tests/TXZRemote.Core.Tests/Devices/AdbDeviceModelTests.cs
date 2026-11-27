using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using Xunit;

namespace TXZRemote.Core.Tests.Devices;

public sealed class AdbDeviceModelTests
{
    [Fact]
    public void PreservesMdnsSerialSpacesAndLongFields()
    {
        var parsed = AdbDeviceModel.Parse(
            "List of devices attached\n" +
            "adb-e984fe62-IFaVzt (2)._adb-tls-connect._tcp device " +
            "product:sheng model:24018RPACC device:sheng transport_id:1\n");

        var device = Assert.Single(parsed);
        Assert.Equal("adb-e984fe62-IFaVzt (2)._adb-tls-connect._tcp", device.Serial);
        Assert.Equal("device", device.State);
        Assert.Equal("sheng", device.Product);
        Assert.Equal("24018RPACC", device.Model);
        Assert.Equal("sheng", device.Device);
        Assert.Equal("1", device.TransportId);
        Assert.True(AdbDeviceModel.IsOnline(device));
        Assert.True(AdbDeviceModel.IsWireless(device));
        Assert.Equal("24018RPACC", AdbDeviceModel.DisplayName(device));
        Assert.Equal("sheng|24018RPACC", AdbDeviceModel.StableKey(device));
        Assert.Equal("sheng，t1", AdbDeviceModel.SecondaryName(device));
    }

    [Fact]
    public void DoesNotTreatTcpSerialAsLongField()
    {
        var parsed = AdbDeviceModel.Parse(
            "List of devices attached\n" +
            "192.168.41.131:42455 device product:sheng model:24018RPACC " +
            "device:sheng transport_id:3\n");

        var device = Assert.Single(parsed);
        Assert.Equal("192.168.41.131:42455", device.Serial);
        Assert.Equal("device", device.State);
        Assert.Equal("3", device.TransportId);
    }

    [Fact]
    public void ParsesSerialWithoutLongFields()
    {
        var parsed = AdbDeviceModel.Parse(
            "List of devices attached\n" +
            "emulator-5554\toffline\n");

        var device = Assert.Single(parsed);
        Assert.Equal("emulator-5554", device.Serial);
        Assert.Equal("offline", device.State);
        Assert.Null(device.Product);
        Assert.Null(device.Model);
        Assert.Null(device.Device);
        Assert.Null(device.TransportId);
        Assert.Empty(AdbDeviceModel.Parse("List of devices attached\n\n"));
    }

    [Fact]
    public void KeepsStableIdentityWhenWirelessChannelChanges()
    {
        var oldDevice = Device("adb-abc._adb-tls-connect._tcp", "device") with
        {
            Product = "sheng",
            Model = "24018RPACC",
            Device = "sheng",
            TransportId = "1"
        };
        var newDevice = oldDevice with
        {
            Serial = "adb-abc (2)._adb-tls-connect._tcp"
        };

        Assert.Equal(AdbDeviceModel.StableKey(oldDevice), AdbDeviceModel.StableKey(newDevice));
        Assert.Equal(
            newDevice.Serial,
            AdbDeviceModel.ReconciledSelection(
                new[] { newDevice },
                oldDevice.Serial,
                AdbDeviceModel.StableKey(oldDevice)));
        Assert.Equal(
            oldDevice.Serial,
            AdbDeviceModel.ReconciledSelection(
                new[] { oldDevice, newDevice },
                oldDevice.Serial,
                AdbDeviceModel.StableKey(oldDevice)));
        Assert.Equal(
            oldDevice.Serial,
            AdbDeviceModel.ReconciledSelection(
                new[]
                {
                    newDevice,
                    newDevice with { Serial = "twin", TransportId = "2" }
                },
                oldDevice.Serial,
                AdbDeviceModel.StableKey(oldDevice)));
    }

    [Fact]
    public void ResolvesAndAutoSelectsTargetsWithOfflineProtection()
    {
        var phone = Device("phone", "device");
        var pad = Device("pad", "device");
        var offlinePhone = Device("phone", "offline");

        Assert.Equal("phone", AdbDeviceModel.ResolveTargetSerial(new[] { phone, pad }, null));
        Assert.Equal("pad", AdbDeviceModel.ResolveTargetSerial(new[] { phone, pad }, "pad"));
        Assert.Null(AdbDeviceModel.ResolveTargetSerial(
            new[] { offlinePhone, pad },
            "phone"));
        Assert.Null(AdbDeviceModel.ResolveTargetSerial(new[] { pad }, "phone"));
        Assert.Equal(
            "pad",
            AdbDeviceModel.AutoSelectedSerial(new[] { offlinePhone, pad }, "phone"));
        Assert.Null(AdbDeviceModel.AutoSelectedSerial(new[] { offlinePhone }, "phone"));
        Assert.Equal(
            "phone",
            AdbDeviceModel.AutoSelectedSerial(
                new[] { phone, pad },
                null,
                AdbDeviceModel.StableKey(phone)));

        var differentDevice = pad with
        {
            Serial = "other",
            Product = "other",
            Model = "other_model",
            Device = "other"
        };
        Assert.Equal(
            phone.Serial,
            AdbDeviceModel.AutoSelectedSerial(
                new[] { differentDevice },
                phone.Serial,
                AdbDeviceModel.StableKey(phone)));
    }

    [Fact]
    public void ParsesLockedUnlockedAndScreenOffDumps()
    {
        const string locked = """
KeyguardServiceDelegate
  showing=true
mDreamingLockscreen=true
isKeyguardShowing=true
""";
        const string unlocked = """
KeyguardServiceDelegate
  showing=false
KeyguardStateMonitor
  mIsShowing=false
mDreamingLockscreen=false
isKeyguardShowing=false
""";
        const string screenOff = """
KeyguardServiceDelegate
  showing=false
screenState=SCREEN_STATE_OFF
KeyguardStateMonitor
  mIsShowing=false
mDreamingLockscreen=false
isKeyguardShowing=false
""";

        Assert.Equal(DeviceScreenState.Locked, DeviceScreenStateParser.Parse(locked));
        Assert.Equal(DeviceScreenState.Unlocked, DeviceScreenStateParser.Parse(unlocked));
        Assert.Equal(DeviceScreenState.ScreenOff, DeviceScreenStateParser.Parse(screenOff));
        Assert.Equal(
            DeviceScreenState.ScreenOff,
            DeviceScreenStateParser.Parse("mWakefulness=Asleep"));
    }

    private static AdbDevice Device(string serial, string state)
    {
        return new AdbDevice(
            serial,
            state,
            "product",
            "model",
            "device",
            "1");
    }
}
