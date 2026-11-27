using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Settings;

namespace TXZRemote.Infrastructure.Adb;

public enum AdbSourceName
{
    CustomFile,
    EnvironmentVariable,
    Bundled,
    System,
    Path
}

public sealed record ResolvedAdb(string Path, AdbSourceName Source);

public sealed partial class AdbRunner : IAdbRunner
{
    private readonly object sync = new();
    private AdbMode mode = AdbMode.Bundled;
    private string customPath = "";
    private string? bundledOverride;
    private ResolvedAdb? cached;
    private string? cachedProblem;

    public void Configure(AdbMode nextMode, string nextCustomPath)
    {
        lock (sync)
        {
            mode = nextMode;
            customPath = nextCustomPath;
            InvalidateCore();
        }
    }

    public void ConfigureBundledPath(string? path)
    {
        lock (sync)
        {
            bundledOverride = path;
            InvalidateCore();
        }
    }

    public void Invalidate()
    {
        lock (sync)
        {
            InvalidateCore();
        }
    }

    public ResolvedAdb? Resolved
    {
        get
        {
            lock (sync)
            {
                return ResolveCore();
            }
        }
    }

    public string? BinaryPath => Resolved?.Path;

    public string SourceName => Resolved is { } resolved ? SourceLabel(resolved.Source) : "";

    public string? OverrideProblem
    {
        get
        {
            lock (sync)
            {
                _ = ResolveCore();
                return mode == AdbMode.Custom ? cachedProblem : null;
            }
        }
    }

    public string Display(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var name = BinaryPath is { } path ? Path.GetFileName(path) : "adb";
        return string.Join(" ", new[] { name }.Concat(args).Select(QuoteToken));
    }

    public async Task<AdbResult> RunAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        var binary = BinaryPath;
        if (binary is null)
        {
            throw new AdbException(
                "未找到 ADB。请在连接管理中指定文件，或安装 Android Platform Tools。\n"
                + $"已检查 {FoundPathDescription()}",
                AdbErrorKind.NotFound);
        }

        var command = Display(args);
        var startInfo = new ProcessStartInfo
        {
            FileName = binary,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false
        };
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new AdbException($"无法运行 {binary}", AdbErrorKind.Failed);
            }
        }
        catch (Exception error) when (error is not AdbException and not OperationCanceledException)
        {
            throw new AdbException($"无法运行 {binary}\n{error.Message}", AdbErrorKind.Failed, error);
        }

        await using var stdout = new MemoryStream();
        await using var stderr = new MemoryStream();
        using var ioCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(
            stdout,
            ioCancellation.Token);
        var stderrTask = process.StandardError.BaseStream.CopyToAsync(
            stderr,
            ioCancellation.Token);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            ioCancellation.Cancel();
            await IgnoreAsync(() => Task.WhenAll(stdoutTask, stderrTask));
            throw;
        }

        if (timedOut)
        {
            KillTree(process);
            ioCancellation.Cancel();
            await IgnoreAsync(() => Task.WhenAll(stdoutTask, stderrTask));
            throw new AdbException(
                $"ADB 等待超过 {Math.Round(timeout.TotalSeconds)} 秒\n{command}",
                AdbErrorKind.TimedOut);
        }

        ioCancellation.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask);
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested)
        {
            await IgnoreAsync(
                () => Task.WhenAll(stdoutTask, stderrTask));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new AdbException($"读取 ADB 输出失败\n{error.Message}", AdbErrorKind.Failed, error);
        }

        var stdoutBytes = stdout.ToArray();
        var stderrBytes = stderr.ToArray();
        var stdoutText = Encoding.UTF8.GetString(stdoutBytes);
        var stderrText = Encoding.UTF8.GetString(stderrBytes);
        var combined = string.Join(
            "\n",
            new[] { stdoutText.Trim(), stderrText.Trim() }.Where(text => text.Length > 0));
        var exitCode = process.ExitCode;
        return new AdbResult(
            command,
            exitCode,
            stdoutBytes,
            stderrBytes,
            stdoutText,
            stderrText,
            combined,
            exitCode == 0);
    }

    public async Task<string?> ReadVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var output = await RunAsync(["version"], TimeSpan.FromSeconds(5), cancellationToken);
            if (!output.IsSuccess)
            {
                return null;
            }

            var line = output.StdoutText
                .Split(["\r\n", "\n"], StringSplitOptions.None)
                .FirstOrDefault(entry => entry.Contains("Version", StringComparison.Ordinal));
            var trimmed = line?.Trim();
            return string.IsNullOrEmpty(trimmed)
                ? (string.IsNullOrEmpty(output.StdoutText.Trim()) ? null : output.StdoutText.Trim())
                : trimmed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public string FoundPathDescription()
    {
        lock (sync)
        {
            var candidates = new List<string>
            {
                $"指定文件  {(string.IsNullOrEmpty(customPath) ? "未指定" : customPath)}",
                $"应用内置  {BundledPath()}"
            };
            candidates.AddRange(CommonPaths());
            return string.Join("\n  ", candidates);
        }
    }

    private static string SourceLabel(AdbSourceName source) => source switch
    {
        AdbSourceName.CustomFile => "指定文件",
        AdbSourceName.EnvironmentVariable => "环境变量 ADB_PATH",
        AdbSourceName.Bundled => "随应用提供",
        AdbSourceName.System => "系统中的 ADB",
        AdbSourceName.Path => "系统 PATH",
        _ => ""
    };

    private ResolvedAdb? ResolveCore()
    {
        if (cached is not null)
        {
            return cached;
        }

        if (mode == AdbMode.Custom)
        {
            var path = customPath.Trim();
            if (IsFile(path))
            {
                cached = new ResolvedAdb(path, AdbSourceName.CustomFile);
                cachedProblem = null;
                return cached;
            }

            cachedProblem = CustomProblem(path);
        }

        var environmentPath = Environment.GetEnvironmentVariable("ADB_PATH")?.Trim();
        if (IsFile(environmentPath))
        {
            cached = new ResolvedAdb(environmentPath!, AdbSourceName.EnvironmentVariable);
            return cached;
        }

        var bundled = BundledPath();
        if (IsFile(bundled))
        {
            cached = new ResolvedAdb(bundled, AdbSourceName.Bundled);
            return cached;
        }

        foreach (var candidate in CommonPaths())
        {
            if (IsFile(candidate))
            {
                cached = new ResolvedAdb(candidate, AdbSourceName.System);
                return cached;
            }
        }

        foreach (var directory in SplitPath(Environment.GetEnvironmentVariable("PATH")))
        {
            var candidate = Path.Combine(directory, "adb.exe");
            if (IsFile(candidate))
            {
                cached = new ResolvedAdb(candidate, AdbSourceName.Path);
                return cached;
            }
        }

        return null;
    }

    private string BundledPath()
    {
        if (!string.IsNullOrWhiteSpace(bundledOverride))
        {
            return bundledOverride;
        }

        return Path.Combine(AppContext.BaseDirectory, "resources", "platform-tools", "adb.exe");
    }

    private static IReadOnlyList<string> CommonPaths()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetEnvironmentVariable("ProgramFiles") ?? "C:\\Program Files";
        return
        [
            Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe"),
            Path.Combine(home, "AppData", "Local", "Android", "Sdk", "platform-tools", "adb.exe"),
            Path.Combine(home, "scoop", "apps", "adb", "current", "adb.exe"),
            "C:\\platform-tools\\adb.exe",
            "C:\\Android\\platform-tools\\adb.exe",
            Path.Combine(programFiles, "Android", "platform-tools", "adb.exe")
        ];
    }

    private static string? CustomProblem(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (!File.Exists(path))
        {
            return "该路径不存在";
        }

        if (!IsFile(path))
        {
            return "该路径不是文件";
        }

        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? null
            : "请选择 adb.exe";
    }

    private static bool IsFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.Directory) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> SplitPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var separator = value.Contains(';') ? ';' : Path.PathSeparator;
        return value
            .Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(entry => entry.Length > 0);
    }

    private static string QuoteToken(string token)
    {
        if (token.Length == 0)
        {
            return "\"\"";
        }

        return SafeTokenRegex().IsMatch(token)
            ? token
            : $"\"{token.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    private static async Task IgnoreAsync(Func<Task> action)
    {
        try
        {
            await action().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }
    }

    private void InvalidateCore()
    {
        cached = null;
        cachedProblem = null;
    }

    [GeneratedRegex("^[A-Za-z0-9\\-_./:=,@+%\\\\]+$")]
    private static partial Regex SafeTokenRegex();
}
