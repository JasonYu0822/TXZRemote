using System.Text.RegularExpressions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Devices;

public static class DeviceScreenStateParser
{
    private static readonly Regex DeviceLineBreakPattern = new(
        @"\r?\n",
        RegexOptions.CultureInvariant);

    public static DeviceScreenState Parse(string dump)
    {
        var lockedSignals = new bool?[]
        {
            BoolValueNamed(dump, "mDreamingLockscreen"),
            BoolValueNamed(dump, "isKeyguardShowing"),
            BoolValueAfterMarker(dump, "showing", "KeyguardServiceDelegate"),
            BoolValueAfterMarker(dump, "mIsShowing", "KeyguardStateMonitor")
        };
        if (lockedSignals.Any(value => value == true))
        {
            return DeviceScreenState.Locked;
        }

        var screenOff =
            BoolValueNamed(dump, "mIsScreenOn") == false ||
            string.Equals(
                StringValueNamed(dump, "screenState"),
                "screen_state_off",
                StringComparison.Ordinal) ||
            dump.Contains("mWakefulness=Asleep", StringComparison.Ordinal) ||
            dump.Contains("mWakefulness=Dozing", StringComparison.Ordinal);

        return screenOff ? DeviceScreenState.ScreenOff : DeviceScreenState.Unlocked;
    }

    private static bool? BoolValueNamed(string text, string key)
    {
        foreach (var line in DeviceLineBreakPattern.Split(text))
        {
            var value = BoolValueNamedInLine(line, key);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    private static bool? BoolValueAfterMarker(string text, string key, string marker)
    {
        var markerIndex = text.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return null;
        }

        var tail = text[(markerIndex + marker.Length)..];
        foreach (var line in DeviceLineBreakPattern.Split(tail).Take(40))
        {
            var value = BoolValueNamedInLine(line, key);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    private static bool? BoolValueNamedInLine(string line, string key)
    {
        var index = line.IndexOf(key, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var cursor = index + key.Length;
        while (cursor < line.Length && (line[cursor] == ' ' || line[cursor] == '\t'))
        {
            cursor += 1;
        }

        if (cursor >= line.Length || line[cursor] != '=')
        {
            return null;
        }

        cursor += 1;
        while (cursor < line.Length && (line[cursor] == ' ' || line[cursor] == '\t'))
        {
            cursor += 1;
        }

        var tail = line[cursor..];
        if (tail.StartsWith("true", StringComparison.Ordinal))
        {
            return true;
        }

        if (tail.StartsWith("false", StringComparison.Ordinal))
        {
            return false;
        }

        return null;
    }

    private static string? StringValueNamed(string text, string key)
    {
        foreach (var line in DeviceLineBreakPattern.Split(text))
        {
            var index = line.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            var cursor = index + key.Length;
            while (cursor < line.Length && (line[cursor] == ' ' || line[cursor] == '\t'))
            {
                cursor += 1;
            }

            if (cursor >= line.Length || line[cursor] != '=')
            {
                continue;
            }

            cursor += 1;
            while (cursor < line.Length && (line[cursor] == ' ' || line[cursor] == '\t'))
            {
                cursor += 1;
            }

            var start = cursor;
            while (cursor < line.Length && !IsJavaScriptWhitespace(line[cursor]))
            {
                cursor += 1;
            }

            if (cursor > start)
            {
                return line[start..cursor].ToLowerInvariant();
            }
        }

        return null;
    }

    private static bool IsJavaScriptWhitespace(char value)
    {
        return char.IsWhiteSpace(value) || value == '\uFEFF';
    }
}
