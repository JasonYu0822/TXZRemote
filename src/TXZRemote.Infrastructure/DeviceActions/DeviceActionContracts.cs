using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;

namespace TXZRemote.Infrastructure.DeviceActions;

public interface IDeviceActionHost
{
    IAdbRunner Adb { get; }
    string? TargetSerial { get; }
    AdbDevice? TargetDevice { get; }
    string? SelectedSerial { get; }
    string? SelectedStableKey { get; }
    bool Busy { get; }
    bool AdbMissing { get; }
    bool AcquireBusy();
    void ReleaseBusy();
    void Log(LogLevel level, string text, string? detail = null);
    void Changed();
}

public interface IMicMuteHost : IDeviceActionHost
{
    bool VirtualMicActive { get; }
}

public interface IMockLocationHost : IDeviceActionHost
{
}

public sealed class MicMuteServiceOptions
{
    public IReadOnlyDictionary<string, StoredMicMuteState> InitialStates { get; init; } =
        new Dictionary<string, StoredMicMuteState>();

    public Action<IReadOnlyDictionary<string, StoredMicMuteState>>? SaveStates { get; init; }
}

public sealed class MockLocationServiceOptions
{
    public TimeSpan CleanupTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan TerminationCommandTimeout { get; init; } =
        TimeSpan.FromMilliseconds(1_200);
    public TimeSpan TerminationDeadline { get; init; } =
        TimeSpan.FromMilliseconds(3_200);
    public TimeSpan BusyWaitInterval { get; init; } =
        TimeSpan.FromMilliseconds(100);

    public IReadOnlyDictionary<string, StoredMockLocationState> InitialStates { get; init; } =
        new Dictionary<string, StoredMockLocationState>();

    public MockLocationPlace? InitialLastPlace { get; init; }

    public Action<
        IReadOnlyDictionary<string, StoredMockLocationState>,
        MockLocationPlace?>? SaveState { get; init; }
}
