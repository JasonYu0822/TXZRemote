using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Media.VirtualMic;

public enum VirtualMicPhase
{
    Idle,
    Checking,
    Ready,
    Starting,
    Streaming,
    Stopping,
    Failed
}

public sealed record VirtualMicSnapshot(
    VirtualMicPhase Phase,
    string? PhaseMessage,
    string TargetPackage,
    string SelectedVoiceIdentifier,
    VirtualMicCapabilities? Capabilities,
    string? CapabilitiesSerial,
    string StatusDetail,
    string? LastError,
    bool IsSynthesizing,
    bool IsPreviewing,
    double SentAudioSeconds,
    VirtualMicRoutingState RoutingState,
    string RoutingText,
    bool IsReapplyingMix,
    bool IsolateDeviceMicrophone,
    bool MicIsolationActive,
    string? MicIsolationPendingSerial,
    string? MicIsolationError,
    bool IsTogglingMicIsolation,
    bool CanDetect,
    bool CanStart,
    bool CanStop,
    bool CanSpeak,
    bool CanReapplyMix,
    bool CanToggleMicIsolation,
    string StatusText,
    string TargetUidText,
    string CapabilitySummary);

public interface IVirtualMicSettingsStore
{
    string VirtualMicTargetPackage { get; }

    string VirtualMicVoiceIdentifier { get; }

    bool VirtualMicIsolateDeviceMicrophone { get; }

    string? VirtualMicMicIsolationPendingSerial { get; }

    void SetVirtualMicTargetPackage(string value);

    void SetVirtualMicVoiceIdentifier(string value);

    void SetVirtualMicIsolateDeviceMicrophone(bool value);

    void SetVirtualMicMicIsolationPendingSerial(string? value);
}

public interface IVirtualMicHost
{
    IAdbRunner Adb { get; }

    IVirtualMicSettingsStore Settings { get; }

    string? TargetSerial { get; }

    string? SelectedSerial { get; }

    IReadOnlyList<AdbDevice> Devices { get; }

    bool Busy { get; }

    bool AdbMissing { get; }

    bool MicMuteCovers(string packageName);

    bool TryAcquireBusy();

    void ReleaseBusy();

    void SetVirtualMicActive(bool active, string? serial = null);

    void Log(LogLevel level, string text, string? detail = null);

    void Changed();
}

public sealed record VirtualMicControllerOptions
{
    public string? JarPath { get; init; }

    public Func<VirtualMicSessionOptions, IVirtualMicSession>? SessionFactory
    {
        get;
        init;
    }

    public IPcmSpeechSynthesizer? SpeechSynthesizer { get; init; }

    public int RestartAttempts { get; init; } = 3;

    public double StableStartSeconds { get; init; } = 14;

    public TimeSpan RestartSettleDelay { get; init; } =
        TimeSpan.FromSeconds(1);

    public TimeSpan TargetPollInterval { get; init; } =
        TimeSpan.FromSeconds(2);

    public TimeSpan TargetStartupDeadline { get; init; } =
        TimeSpan.FromSeconds(34);

    public TimeSpan RouteFirstDelay { get; init; } =
        TimeSpan.FromSeconds(1);

    public TimeSpan RoutePollInterval { get; init; } =
        TimeSpan.FromSeconds(3);

    public TimeSpan StopTimeout { get; init; } =
        TimeSpan.FromSeconds(15);

    public TimeSpan IsolationRestoreTimeout { get; init; } =
        TimeSpan.FromSeconds(10);
}

internal sealed class VirtualMicOperationCancelledException : Exception
{
    public VirtualMicOperationCancelledException()
        : base("操作已取消")
    {
    }
}
