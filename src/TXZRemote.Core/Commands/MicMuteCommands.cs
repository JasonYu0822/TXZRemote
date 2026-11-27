using System.Text.RegularExpressions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public static class MicMuteCommands
{
    public const string DefaultMicMutePackage = "com.txzing.voiceassistant";

    private static readonly Regex LineBreakPattern = new(
        @"\r?\n",
        RegexOptions.CultureInvariant);

    private static readonly Regex AppOpsValueSeparatorPattern = new(
        @"[ \t;]+",
        RegexOptions.CultureInvariant);

    public static string[] AppModeArgs(
        string packageName,
        string? targetSerial,
        string appOpsMode)
    {
        if (string.IsNullOrEmpty(targetSerial))
        {
            return Array.Empty<string>();
        }

        var packageValue = JsText.Trim(packageName);
        if (packageValue.Length == 0 || JsText.ContainsWhitespace(packageValue))
        {
            return Array.Empty<string>();
        }

        return new[]
        {
            "-s",
            targetSerial,
            "shell",
            "cmd",
            "appops",
            "set",
            "--user",
            "0",
            "--uid",
            packageValue,
            "RECORD_AUDIO",
            appOpsMode
        };
    }

    public static string[] Args(
        MicMuteMode mode,
        string packageName,
        string? targetSerial,
        bool enabled)
    {
        if (string.IsNullOrEmpty(targetSerial))
        {
            return Array.Empty<string>();
        }

        if (mode == MicMuteMode.App)
        {
            return AppModeArgs(
                packageName,
                targetSerial,
                enabled ? "ignore" : "default");
        }

        return new[]
        {
            "-s",
            targetSerial,
            "shell",
            "cmd",
            "sensor_privacy",
            enabled ? "enable" : "disable",
            "0",
            "microphone"
        };
    }

    public static string[] QueryArgs(
        MicMuteMode mode,
        string packageName,
        string? targetSerial)
    {
        if (mode != MicMuteMode.App || string.IsNullOrEmpty(targetSerial))
        {
            return Array.Empty<string>();
        }

        var packageValue = JsText.Trim(packageName);
        if (packageValue.Length == 0 || JsText.ContainsWhitespace(packageValue))
        {
            return Array.Empty<string>();
        }

        return new[]
        {
            "-s",
            targetSerial,
            "shell",
            "cmd",
            "appops",
            "get",
            "--user",
            "0",
            "--uid",
            packageValue,
            "RECORD_AUDIO"
        };
    }

    public static string? ParseAppOpsRecordAudioMode(string output)
    {
        foreach (var rawLine in LineBreakPattern.Split(output))
        {
            var line = JsText.Trim(rawLine);
            var index = line.IndexOf("RECORD_AUDIO:", StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            var rest = JsText.Trim(line[(index + "RECORD_AUDIO:".Length)..]);
            var mode = AppOpsValueSeparatorPattern
                .Split(rest)
                .FirstOrDefault(value => value.Length > 0);
            if (mode is not null)
            {
                return mode.ToLowerInvariant();
            }
        }

        return null;
    }

    public static bool ModeBlocksMicrophone(string? mode)
    {
        return mode is not null &&
            (string.Equals(mode, "ignore", StringComparison.Ordinal) ||
                string.Equals(mode, "deny", StringComparison.Ordinal));
    }

    public static IReadOnlyList<string> ParsePackageList(string output)
    {
        var packages = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in LineBreakPattern.Split(output))
        {
            var line = JsText.Trim(rawLine);
            if (!line.StartsWith("package:", StringComparison.Ordinal))
            {
                continue;
            }

            var packageName = line["package:".Length..];
            if (packageName.Length > 0)
            {
                packages.Add(packageName);
            }
        }

        return packages.OrderBy(packageName => packageName, StringComparer.Ordinal).ToArray();
    }

    public static bool RecordMatchesDevice(
        string? appliedStableKey,
        string? currentStableKey)
    {
        if (appliedStableKey is null)
        {
            return true;
        }

        if (currentStableKey is null)
        {
            return false;
        }

        return string.Equals(appliedStableKey, currentStableKey, StringComparison.Ordinal);
    }

    public static bool Covers(
        bool active,
        MicMuteMode? appliedMode,
        string? appliedPackage,
        string packageName)
    {
        if (!active)
        {
            return false;
        }

        var target = JsText.Trim(packageName);
        if (appliedMode == MicMuteMode.Device)
        {
            return true;
        }

        if (appliedMode == MicMuteMode.App)
        {
            return appliedPackage is null ||
                string.Equals(
                    JsText.Trim(appliedPackage),
                    target,
                    StringComparison.Ordinal);
        }

        return true;
    }
}
