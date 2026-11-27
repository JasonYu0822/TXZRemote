using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Logging;

public sealed record LogcatOutput(
    bool IsSuccess,
    int ExitCode,
    string Combined);

public static class Logcat
{
    public const int LineLimit = 200;
    public const int TextLimit = 24_000;
    public const string QueueFullSection =
        "--- logcat 未读取 ---\n等待中的 logcat 请求过多";

    public static string? AvailableSerial(
        bool enabled,
        bool stopped,
        bool adbAvailable,
        string? targetSerial)
    {
        if (!enabled || stopped || !adbAvailable || string.IsNullOrEmpty(targetSerial))
        {
            return null;
        }

        return targetSerial;
    }

    public static string? SerialForLog(
        LogLevel level,
        bool? explicitCapture,
        bool enabled,
        bool stopped,
        bool adbAvailable,
        string? targetSerial)
    {
        return ShouldCaptureForLog(level, explicitCapture)
            ? AvailableSerial(enabled, stopped, adbAvailable, targetSerial)
            : null;
    }

    public static bool IsTargetedAdbArgs(IReadOnlyList<string> args)
    {
        return args.Count >= 3 &&
            string.Equals(args[0], "-s", StringComparison.Ordinal) &&
            !args.Any(value => string.Equals(value, "logcat", StringComparison.Ordinal));
    }

    public static string? TargetedSerial(
        bool enabled,
        bool stopped,
        bool adbAvailable,
        string? targetSerial,
        IReadOnlyList<string> args)
    {
        var serial = AvailableSerial(
            enabled,
            stopped,
            adbAvailable,
            targetSerial);
        if (serial is null ||
            args.Count < 3 ||
            !string.Equals(args[0], "-s", StringComparison.Ordinal) ||
            !string.Equals(args[1], targetSerial, StringComparison.Ordinal) ||
            args.Any(value => string.Equals(value, "logcat", StringComparison.Ordinal)))
        {
            return null;
        }

        return serial;
    }

    public static string[] Args(string serial)
    {
        return new[]
        {
            "-s",
            serial,
            "shell",
            "logcat",
            "-d",
            "-t",
            LineLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-v",
            "threadtime"
        };
    }

    public static string FormatSection(LogcatOutput output)
    {
        var heading = $"--- logcat 最近 {LineLimit} 行 ---";
        var body = JsText.Trim(output.Combined);
        if (!output.IsSuccess)
        {
            var lines = new List<string>
            {
                heading,
                $"读取失败（exit {output.ExitCode}）"
            };
            var truncated = Truncate(body);
            if (truncated.Length > 0)
            {
                lines.Add(truncated);
            }

            return string.Join("\n", lines);
        }

        return body.Length == 0
            ? $"{heading}\n无输出"
            : $"{heading}\n{Truncate(body)}";
    }

    public static string Truncate(string text)
    {
        if (text.Length <= TextLimit)
        {
            return text;
        }

        return $"[较早内容已截断]\n{text[(text.Length - TextLimit)..]}";
    }

    public static bool ShouldCaptureForLog(LogLevel level, bool? explicitCapture = null)
    {
        return explicitCapture ??
            (level == LogLevel.Success || level == LogLevel.Error);
    }
}

public sealed class LogcatQueueGate
{
    public const int MaximumQueued = 3;

    private int activeCount;

    public int ActiveCount => activeCount;

    public bool TryBegin()
    {
        if (activeCount >= MaximumQueued)
        {
            return false;
        }

        activeCount += 1;
        return true;
    }

    public void Complete()
    {
        if (activeCount > 0)
        {
            activeCount -= 1;
        }
    }
}
