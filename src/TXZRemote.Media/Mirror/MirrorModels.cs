using TXZRemote.Core.Domain;
using TXZRemote.Core.Abstractions;
using TXZRemote.Media.Scrcpy;

namespace TXZRemote.Media.Mirror;

public enum MirrorPhase
{
    Idle,
    Starting,
    WaitingForVideo,
    Streaming,
    Stopping,
    Failed
}

public sealed record MirrorCache(
    VideoSize? VideoSize,
    byte[]? ConfigPayload,
    IReadOnlyList<MirrorVideoPacket> GopPackets,
    bool ControlEnabled,
    string? Serial);

public sealed record MirrorSnapshot(
    MirrorPhase Phase,
    string? PhaseMessage,
    bool ControlEnabled,
    bool FirstFrameReceived,
    VideoSize? VideoSize,
    string StatusText,
    string StatusDetail,
    bool CanStart,
    bool CanStop,
    bool CanChangeControlMode,
    bool ShowsDisconnectedOverlay);

public interface IMirrorHost
{
    IAdbRunner Adb { get; }

    string? TargetSerial { get; }

    string? SelectedSerial { get; }

    bool MirrorControlPreference { get; }

    bool TryAcquireBusy();

    void ReleaseBusy();

    void SetScreenMirrorActive(bool active, string? serial = null);

    void Log(LogLevel level, string text, string? detail = null);

    void SetMirrorControlPreference(bool enabled);
}

public sealed record MirrorControllerOptions
{
    public bool? ControlEnabled { get; init; }

    public string? ServerPath { get; init; }

    public int? MaxSize { get; init; }

    public int? MaxFps { get; init; }

    public int? BitRate { get; init; }

    public Func<ScrcpySessionOptions, IScrcpySession>? SessionFactory
    {
        get;
        init;
    }
}
