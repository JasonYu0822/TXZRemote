using System.Text;
using TXZRemote.Core.Abstractions;

namespace TXZRemote.Infrastructure.Tests;

public sealed record AdbCall(
    IReadOnlyList<string> Args,
    TimeSpan Timeout);

public sealed class FakeAdbRunner : IAdbRunner
{
    private readonly object sync = new();
    private readonly List<AdbCall> calls = new();

    public string? BinaryPath { get; set; } = @"C:\fake\adb.exe";
    public string SourceName => "测试 ADB";
    public string? OverrideProblem => null;
    public Func<IReadOnlyList<string>, AdbResult>? Handler { get; set; }

    public IReadOnlyList<AdbCall> Calls
    {
        get
        {
            lock (sync)
            {
                return calls.ToArray();
            }
        }
    }

    public string Display(IReadOnlyList<string> args)
    {
        return string.Join(" ", new[] { "adb.exe" }.Concat(args));
    }

    public Task<AdbResult> RunAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
        {
            calls.Add(new AdbCall(args.ToArray(), timeout));
        }

        var handler = Handler;
        return Task.FromResult(
            handler is null
                ? Success(string.Empty, args)
                : handler(args));
    }

    public Task<string?> ReadVersionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>("fake-adb");
    }

    public static AdbResult Success(
        string stdout,
        IReadOnlyList<string>? args = null,
        string? combined = null)
    {
        var bytes = Encoding.UTF8.GetBytes(stdout);
        var command = args is null ? "adb.exe" : string.Join(" ", args);
        return new AdbResult(
            command,
            0,
            bytes,
            Array.Empty<byte>(),
            stdout,
            string.Empty,
            combined ?? stdout.Trim(),
            true);
    }

    public static AdbResult Failure(
        string stderr,
        IReadOnlyList<string>? args = null,
        string? combined = null)
    {
        var bytes = Encoding.UTF8.GetBytes(stderr);
        var command = args is null ? "adb.exe" : string.Join(" ", args);
        return new AdbResult(
            command,
            1,
            Array.Empty<byte>(),
            bytes,
            string.Empty,
            stderr,
            combined ?? stderr.Trim(),
            false);
    }
}
