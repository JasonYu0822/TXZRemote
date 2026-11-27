using System.Globalization;

namespace TXZRemote.DeviceHarness;

internal sealed record HarnessOptions(
    string Suite,
    string? Serial,
    string? AdbPath,
    bool Execute,
    TimeSpan Timeout)
{
    public static readonly string[] Suites =
    [
        "adb",
        "pair",
        "broadcast",
        "vmic",
        "mirror",
        "location",
        "cleanup"
    ];

    public const string Usage =
        """
        Usage:
          TXZRemote.DeviceHarness --suite <adb|pair|broadcast|vmic|mirror|location|cleanup>
                                  [--serial <serial>] [--adb <adb.exe>]
                                  [--execute] [--timeout-seconds <1-3600>]

        Default mode is read-only preflight. Only cleanup mutates device state,
        and only when --execute is supplied. It never restarts adb, changes
        system partitions, or installs APKs.
        """;

    public static HarnessParseResult Parse(string[] args)
    {
        if (args.Any(
                argument => string.Equals(argument, "--help", StringComparison.Ordinal) ||
                    string.Equals(argument, "-h", StringComparison.Ordinal)))
        {
            return new HarnessParseResult(null, null, ShowHelp: true);
        }

        string? suite = null;
        string? serial = null;
        string? adbPath = null;
        var execute = false;
        var timeoutSeconds = 15;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case "--suite":
                    if (suite is not null)
                    {
                        return HarnessParseResult.Fail("--suite 只能指定一次");
                    }

                    if (!TryNextValue(args, ref index, out var suiteValue))
                    {
                        return HarnessParseResult.Fail("--suite 缺少值");
                    }

                    suiteValue = suiteValue.Trim();
                    if (!Suites.Contains(suiteValue, StringComparer.Ordinal))
                    {
                        return HarnessParseResult.Fail(
                            $"未知 suite: {suiteValue}；可选 {string.Join(", ", Suites)}");
                    }

                    suite = suiteValue;
                    break;

                case "--serial":
                    if (serial is not null)
                    {
                        return HarnessParseResult.Fail("--serial 只能指定一次");
                    }

                    if (!TryNextValue(args, ref index, out var serialValue) ||
                        serialValue.Trim().Length == 0)
                    {
                        return HarnessParseResult.Fail("--serial 缺少非空值");
                    }

                    serial = serialValue.Trim();
                    break;

                case "--adb":
                    if (adbPath is not null)
                    {
                        return HarnessParseResult.Fail("--adb 只能指定一次");
                    }

                    if (!TryNextValue(args, ref index, out var adbValue) ||
                        adbValue.Trim().Length == 0)
                    {
                        return HarnessParseResult.Fail("--adb 缺少非空路径");
                    }

                    try
                    {
                        adbValue = Path.GetFullPath(
                            Environment.ExpandEnvironmentVariables(adbValue.Trim()));
                    }
                    catch (Exception error) when (
                        error is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        return HarnessParseResult.Fail(
                            $"--adb 路径无效: {error.Message}");
                    }

                    try
                    {
                        if (!File.Exists(adbValue) ||
                            (File.GetAttributes(adbValue) &
                                FileAttributes.Directory) != 0)
                        {
                            return HarnessParseResult.Fail(
                                $"--adb 文件不存在: {adbValue}");
                        }
                    }
                    catch (Exception error) when (
                        error is IOException or UnauthorizedAccessException)
                    {
                        return HarnessParseResult.Fail(
                            $"--adb 路径不可读取: {error.Message}");
                    }

                    adbPath = adbValue;
                    break;

                case "--execute":
                    if (execute)
                    {
                        return HarnessParseResult.Fail("--execute 只能指定一次");
                    }

                    execute = true;
                    break;

                case "--timeout-seconds":
                    if (!TryNextValue(args, ref index, out var timeoutValue) ||
                        !int.TryParse(
                            timeoutValue,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out timeoutSeconds) ||
                        timeoutSeconds is < 1 or > 3600)
                    {
                        return HarnessParseResult.Fail(
                            "--timeout-seconds 应为 1-3600 的整数");
                    }

                    break;

                default:
                    return HarnessParseResult.Fail($"未知参数: {argument}");
            }
        }

        if (suite is null)
        {
            return HarnessParseResult.Fail("缺少 --suite");
        }

        return new HarnessParseResult(
            new HarnessOptions(
                suite,
                serial,
                adbPath,
                execute,
                TimeSpan.FromSeconds(timeoutSeconds)),
            null,
            ShowHelp: false);
    }

    private static bool TryNextValue(
        IReadOnlyList<string> args,
        ref int index,
        out string value)
    {
        if (index + 1 >= args.Count)
        {
            value = string.Empty;
            return false;
        }

        index += 1;
        value = args[index];
        return true;
    }
}

internal sealed record HarnessParseResult(
    HarnessOptions? Options,
    string? Error,
    bool ShowHelp)
{
    public static HarnessParseResult Fail(string error)
    {
        return new HarnessParseResult(null, error, ShowHelp: false);
    }
}
