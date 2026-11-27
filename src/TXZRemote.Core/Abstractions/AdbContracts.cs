namespace TXZRemote.Core.Abstractions;

public sealed record AdbResult(
    string Command,
    int ExitCode,
    byte[] Stdout,
    byte[] Stderr,
    string StdoutText,
    string StderrText,
    string Combined,
    bool IsSuccess);

public enum AdbErrorKind
{
    NotFound,
    Failed,
    TimedOut
}

public sealed class AdbException : Exception
{
    public AdbException(string message, AdbErrorKind kind)
        : base(message)
    {
        Kind = kind;
    }

    public AdbException(string message, AdbErrorKind kind, Exception innerException)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public AdbErrorKind Kind { get; }
}

public interface IAdbRunner
{
    string? BinaryPath { get; }
    string SourceName { get; }
    string? OverrideProblem { get; }

    string Display(IReadOnlyList<string> args);

    Task<AdbResult> RunAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken);

    Task<string?> ReadVersionAsync(CancellationToken cancellationToken);
}
