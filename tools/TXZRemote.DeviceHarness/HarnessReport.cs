namespace TXZRemote.DeviceHarness;

internal enum HarnessCheckStatus
{
    Pass,
    Warn,
    Fail
}

internal sealed record HarnessCheck(
    HarnessCheckStatus Status,
    string Name,
    string Detail);

internal sealed class HarnessReport
{
    private readonly List<HarnessCheck> checks = [];
    private readonly HarnessOptions options;
    private int? forcedExitCode;

    public HarnessReport(HarnessOptions options)
    {
        this.options = options;
    }

    public IReadOnlyList<HarnessCheck> Checks => checks;

    public int PassCount => checks.Count(check => check.Status == HarnessCheckStatus.Pass);

    public int WarnCount => checks.Count(check => check.Status == HarnessCheckStatus.Warn);

    public int FailCount => checks.Count(check => check.Status == HarnessCheckStatus.Fail);

    public void WriteHeader()
    {
        Console.WriteLine("TXZRemote.DeviceHarness");
        Console.WriteLine(
            $"suite={options.Suite} mode={(options.Execute ? "execute" : "read-only")} " +
            $"serial={options.Serial ?? "auto"} " +
            $"timeout={options.Timeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}s " +
            $"adb={options.AdbPath ?? "auto"}");
    }

    public void Pass(string name, string detail = "ok")
    {
        Add(HarnessCheckStatus.Pass, name, detail);
    }

    public void Warn(string name, string detail)
    {
        Add(HarnessCheckStatus.Warn, name, detail);
    }

    public void Fail(string name, string detail)
    {
        Add(HarnessCheckStatus.Fail, name, detail);
    }

    public void ForceExitCode(int exitCode)
    {
        forcedExitCode = exitCode;
    }

    public int CalculateExitCode()
    {
        if (forcedExitCode == 2)
        {
            return 2;
        }

        if (FailCount > 0)
        {
            return 3;
        }

        return forcedExitCode ?? 0;
    }

    public void WriteSummary(int exitCode)
    {
        Console.WriteLine(
            $"SUMMARY suite={options.Suite} pass={PassCount} warn={WarnCount} " +
            $"fail={FailCount} exit={exitCode}");
    }

    private void Add(
        HarnessCheckStatus status,
        string name,
        string detail)
    {
        var oneLine = HarnessText.OneLine(detail);
        if (oneLine.Length == 0)
        {
            oneLine = "ok";
        }

        var value = new HarnessCheck(
            status,
            string.IsNullOrWhiteSpace(name) ? "check" : name.Trim(),
            oneLine);
        checks.Add(value);
        Console.WriteLine(
            $"{StatusLabel(status)}  {value.Name} | {value.Detail}");
    }

    private static string StatusLabel(HarnessCheckStatus status)
    {
        return status switch
        {
            HarnessCheckStatus.Pass => "PASS",
            HarnessCheckStatus.Warn => "WARN",
            HarnessCheckStatus.Fail => "FAIL",
            _ => "FAIL"
        };
    }
}

internal static class HarnessText
{
    private const int MaxDetailLength = 900;

    public static string OneLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var parts = value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select(part => part.Trim())
            .Where(part => part.Length > 0);
        var oneLine = string.Join(" / ", parts);
        return oneLine.Length <= MaxDetailLength
            ? oneLine
            : $"{oneLine[..(MaxDetailLength - 3)]}...";
    }

    public static string FirstNonEmptyLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Length > 0) ?? "";
    }
}
