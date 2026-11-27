using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TXZRemote.Core.Commands;

public static class AdbCommandBuilder
{
    private static readonly Regex CommandTokenSeparatorPattern = new(
        @"[ \t\n]+",
        RegexOptions.CultureInvariant);

    private static readonly HashSet<string> GlobalCommandsValue = new(
        new[]
        {
            "devices",
            "connect",
            "disconnect",
            "pair",
            "kill-server",
            "start-server",
            "version",
            "mdns",
            "host-features",
            "server-status"
        },
        StringComparer.Ordinal);

    public static IReadOnlySet<string> GlobalCommands => GlobalCommandsValue;

    public static bool AdbOutputIndicatesFailure(string output)
    {
        var lower = output.ToLowerInvariant();
        if (lower.Length == 0)
        {
            return false;
        }

        return FailureMarkers.Any(
            marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    public static string PercentEncode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var output = new StringBuilder(bytes.Length);
        foreach (var value in bytes)
        {
            var character = (char)value;
            if (IsPercentSafe(character))
            {
                output.Append(character);
            }
            else
            {
                output.Append('%');
                output.Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return output.ToString();
    }

    public static string MakeDataUri(
        string template,
        string voice,
        bool encodeAsPercent)
    {
        var trimmedTemplate = JsText.Trim(template);
        var payload = encodeAsPercent ? PercentEncode(voice) : voice;

        var baseValue = trimmedTemplate;
        var fragment = string.Empty;
        var hashIndex = baseValue.IndexOf('#');
        if (hashIndex >= 0)
        {
            fragment = baseValue[hashIndex..];
            baseValue = baseValue[..hashIndex];
        }

        var separator = baseValue.Contains('?')
            ? baseValue.EndsWith("?", StringComparison.Ordinal) ||
                baseValue.EndsWith("&", StringComparison.Ordinal)
                ? string.Empty
                : "&"
            : "?";
        return $"{baseValue}{separator}{payload}{fragment}";
    }

    public static IReadOnlyList<string> CommandTokens(string command)
    {
        return CommandTokenSeparatorPattern
            .Split(command)
            .Where(token => token.Length > 0)
            .ToArray();
    }

    public static string[] CommandArgsFor(string command, string? targetSerial)
    {
        var tokens = CommandTokens(command);
        if (tokens.Count == 0)
        {
            return Array.Empty<string>();
        }

        if (GlobalCommandsValue.Contains(tokens[0]))
        {
            return tokens.ToArray();
        }

        return targetSerial is not null
            ? new[] { "-s", targetSerial! }.Concat(tokens).ToArray()
            : tokens.ToArray();
    }

    public static string[] BroadcastArgs(
        string action,
        string uri,
        string extra,
        string? targetSerial)
    {
        var args = new List<string>
        {
            "shell",
            "am",
            "broadcast",
            "-a",
            JsText.Trim(action),
            "-d",
            uri
        };
        args.AddRange(CommandTokens(extra));

        if (targetSerial is not null)
        {
            args.Insert(0, targetSerial);
            args.Insert(0, "-s");
        }

        return args.ToArray();
    }

    private static bool IsPercentSafe(char value)
    {
        return (value >= 'A' && value <= 'Z') ||
            (value >= 'a' && value <= 'z') ||
            (value >= '0' && value <= '9') ||
            value == '-' ||
            value == '.' ||
            value == '_' ||
            value == '~';
    }

    private static readonly string[] FailureMarkers =
    {
        "error:",
        "exception",
        "failed",
        "failure",
        "cannot connect",
        "unable to connect",
        "protocol fault",
        "no devices/emulators found"
    };
}
