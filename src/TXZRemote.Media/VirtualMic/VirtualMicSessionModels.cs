using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Media.VirtualMic;

public enum VirtualMicSessionErrorKind
{
    HelperMissing,
    CommandFailed,
    InvalidForwardPort,
    Socket,
    Timeout,
    HelperExited,
    Stopped
}

public sealed class VirtualMicSessionException : Exception
{
    public VirtualMicSessionException(
        VirtualMicSessionErrorKind kind,
        string message)
        : base(message)
    {
        Kind = kind;
    }

    public VirtualMicSessionException(
        VirtualMicSessionErrorKind kind,
        string message,
        Exception innerException)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public VirtualMicSessionErrorKind Kind { get; }
}

public interface IVirtualMicProcess : IAsyncDisposable
{
    bool HasExited { get; }

    int? ExitCode { get; }

    void Kill();

    Task WaitForExitAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public interface IVirtualMicProcessLauncher
{
    IVirtualMicProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> onOutputLine,
        Action<int?> onExited);
}

public interface IVirtualMicSocket : IAsyncDisposable
{
    Stream Stream { get; }

    bool IsOpen { get; }

    void Close();
}

public interface IVirtualMicConnector
{
    Task<IVirtualMicSocket> ConnectAsync(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public interface IVirtualMicSession : IAsyncDisposable
{
    string Serial { get; }

    int TargetUid { get; }

    bool IsRunning { get; }

    bool IsReady { get; }

    int? ForwardedPort { get; }

    int? RemotePid { get; }

    event Action<string>? LogReceived;

    event Action<string>? Terminated;

    event Action<long>? FramesSent;

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    void Enqueue(ReadOnlySpan<short> samples);

    void ClearPendingAudio();

    Task<IReadOnlyList<VirtualMicRecord>> RecordRoutingAsync(
        CancellationToken cancellationToken = default);
}

public sealed record VirtualMicSessionOptions(
    string Serial,
    int TargetUid,
    IAdbRunner Adb)
{
    public string? JarPath { get; init; }

    public IVirtualMicProcessLauncher? ProcessLauncher { get; init; }

    public IVirtualMicConnector? Connector { get; init; }

    public Action<string>? OnLog { get; init; }

    public Action<string>? OnTerminated { get; init; }

    public Action<long>? OnFrames { get; init; }

    public TimeSpan ReadyTimeout { get; init; } =
        TimeSpan.FromSeconds(15);

    public TimeSpan ReadyPollInterval { get; init; } =
        TimeSpan.FromMilliseconds(100);

    public TimeSpan ConnectTimeout { get; init; } =
        TimeSpan.FromSeconds(10);

    public TimeSpan ConnectAttemptTimeout { get; init; } =
        TimeSpan.FromSeconds(1);

    public TimeSpan ConnectRetryInterval { get; init; } =
        TimeSpan.FromMilliseconds(120);

    public TimeSpan PushTimeout { get; init; } =
        TimeSpan.FromSeconds(30);

    public TimeSpan ForwardTimeout { get; init; } =
        TimeSpan.FromSeconds(10);

    public TimeSpan RoutingTimeout { get; init; } =
        TimeSpan.FromSeconds(10);

    public TimeSpan ProcessExitTimeout { get; init; } =
        TimeSpan.FromSeconds(1);

    public TimeSpan CleanupCommandTimeout { get; init; } =
        TimeSpan.FromSeconds(2);
}

public static class VirtualMicJarPath
{
    public static string? Resolve(string? explicitPath = null)
    {
        var candidates = new[]
        {
            explicitPath,
            Environment.GetEnvironmentVariable("TXZ_VMIC_JAR"),
            Path.Combine(
                AppContext.BaseDirectory,
                "resources",
                "txz-vmic.jar"),
            Path.Combine(AppContext.BaseDirectory, "txz-vmic.jar"),
            Path.Combine(
                Environment.CurrentDirectory,
                "resources",
                "txz-vmic.jar"),
            Path.Combine(
                Environment.CurrentDirectory,
                "WindowsPort",
                "resources",
                "txz-vmic.jar")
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
