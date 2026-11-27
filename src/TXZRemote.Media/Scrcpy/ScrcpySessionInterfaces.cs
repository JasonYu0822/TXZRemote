using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Media.Scrcpy;

public enum ScrcpySessionErrorKind
{
    ServerMissing,
    CommandFailed,
    InvalidForwardPort,
    InvalidHandshake,
    UnsupportedCodec,
    Socket,
    Timeout,
    Process
}

public sealed class ScrcpySessionException : Exception
{
    public ScrcpySessionException(
        ScrcpySessionErrorKind kind,
        string message)
        : base(message)
    {
        Kind = kind;
    }

    public ScrcpySessionException(
        ScrcpySessionErrorKind kind,
        string message,
        Exception innerException)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public ScrcpySessionErrorKind Kind { get; }
}

public sealed record ScrcpySessionCache(
    VideoSize? VideoSize,
    byte[]? ConfigPayload,
    IReadOnlyList<MirrorVideoPacket> GopPackets,
    bool ControlEnabled,
    string Serial);

public interface IScrcpySession : IAsyncDisposable
{
    string Serial { get; }

    bool ControlEnabled { get; }

    bool IsRunning { get; }

    VideoSize? VideoSize { get; }

    byte[]? ConfigPayload { get; }

    event Action<MirrorVideoPacket>? VideoPacketReceived;

    event Action<VideoSize>? SessionSizeChanged;

    event Action<string>? StateChanged;

    event Action<string>? LogReceived;

    event Action<string>? Terminated;

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    bool SendControl(ReadOnlyMemory<byte> data);

    ScrcpySessionCache GetCache();
}

public interface IScrcpyProcess : IAsyncDisposable
{
    bool HasExited { get; }

    int? ExitCode { get; }

    void Kill();

    Task WaitForExitAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public interface IScrcpyProcessLauncher
{
    IScrcpyProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> onOutputLine,
        Action<int?> onExited);
}

public interface IScrcpySocket : IAsyncDisposable
{
    bool IsOpen { get; }

    ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken);

    ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken);

    void Close();
}

public interface ITcpConnector
{
    Task<IScrcpySocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed record ScrcpySessionOptions(
    string Serial,
    bool Control,
    IAdbRunner Adb)
{
    public string? ServerPath { get; init; }

    public int MaxSize { get; init; } = 1920;

    public int MaxFps { get; init; } = 60;

    public int BitRate { get; init; } = 8_000_000;

    public int? Scid { get; init; }

    public Action<MirrorVideoPacket>? OnVideoPacket { get; init; }

    public Action<VideoSize>? OnSessionSize { get; init; }

    public Action<string>? OnState { get; init; }

    public Action<string>? OnLog { get; init; }

    public Action<string>? OnTerminated { get; init; }

    public IScrcpyProcessLauncher? ProcessLauncher { get; init; }

    public ITcpConnector? Connector { get; init; }

    public TimeSpan VideoConnectTimeout { get; init; } =
        TimeSpan.FromSeconds(12);

    public TimeSpan VideoConnectAttemptTimeout { get; init; } =
        TimeSpan.FromSeconds(1.5);

    public TimeSpan VideoHandshakeTimeout { get; init; } =
        TimeSpan.FromSeconds(1.2);

    public TimeSpan ControlConnectTimeout { get; init; } =
        TimeSpan.FromSeconds(5);

    public TimeSpan ControlConnectAttemptTimeout { get; init; } =
        TimeSpan.FromSeconds(1.2);

    public TimeSpan DeviceNameReadTimeout { get; init; } =
        TimeSpan.FromSeconds(5);

    public TimeSpan CodecReadTimeout { get; init; } =
        TimeSpan.FromSeconds(5);

    public TimeSpan SessionHeaderReadTimeout { get; init; } =
        TimeSpan.FromSeconds(10);

    public TimeSpan PacketReadTimeout { get; init; } =
        TimeSpan.FromSeconds(30);

    public TimeSpan PacketHeaderReadTimeout { get; init; } =
        TimeSpan.FromSeconds(120);

    public TimeSpan ProcessExitTimeout { get; init; } =
        TimeSpan.FromSeconds(1.5);

    public TimeSpan CleanupCommandTimeout { get; init; } =
        TimeSpan.FromMilliseconds(2500);
}

public static class ScrcpyServerPath
{
    public static string? Resolve(string? explicitPath = null)
    {
        var candidates = new[]
        {
            explicitPath,
            Environment.GetEnvironmentVariable("SCRCPY_SERVER_PATH"),
            Path.Combine(
                AppContext.BaseDirectory,
                "resources",
                "scrcpy-server"),
            Path.Combine(AppContext.BaseDirectory, "scrcpy-server"),
            Path.Combine(
                Environment.CurrentDirectory,
                "resources",
                "scrcpy-server"),
            Path.Combine(
                Environment.CurrentDirectory,
                "WindowsPort",
                "resources",
                "scrcpy-server")
        };

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) &&
                File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }
}
