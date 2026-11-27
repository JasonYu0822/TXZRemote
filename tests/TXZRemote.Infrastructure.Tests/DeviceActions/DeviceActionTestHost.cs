using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Infrastructure.DeviceActions;
using TXZRemote.Infrastructure.Tests;

namespace TXZRemote.Infrastructure.Tests.DeviceActions;

public sealed record DeviceActionLog(
    LogLevel Level,
    string Text,
    string? Detail);

public sealed class DeviceActionTestHost : IMicMuteHost, IMockLocationHost
{
    public DeviceActionTestHost(FakeAdbRunner fake)
        : this((IAdbRunner)fake)
    {
    }

    public DeviceActionTestHost(IAdbRunner adb)
    {
        Adb = adb;
        Fake = adb as FakeAdbRunner;
    }

    public FakeAdbRunner? Fake { get; }
    public IAdbRunner Adb { get; }

    public string? TargetSerial { get; set; }
    public AdbDevice? TargetDevice { get; set; }
    public string? SelectedSerial { get; set; }
    public string? SelectedStableKey { get; set; }
    public bool Busy { get; private set; }
    public bool AdbMissing { get; set; }
    public bool VirtualMicActive { get; set; }

    public List<DeviceActionLog> Logs { get; } = new();
    public int ChangedCount { get; private set; }

    public bool AcquireBusy()
    {
        if (Busy)
        {
            return false;
        }

        Busy = true;
        return true;
    }

    public void ReleaseBusy()
    {
        Busy = false;
    }

    public void Log(LogLevel level, string text, string? detail = null)
    {
        Logs.Add(new DeviceActionLog(level, text, detail));
    }

    public void Changed()
    {
        ChangedCount += 1;
    }
}
