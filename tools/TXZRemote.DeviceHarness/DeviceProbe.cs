using System.Globalization;
using System.Text.RegularExpressions;

namespace TXZRemote.DeviceHarness;

internal enum RemoteProcessKind
{
    Unknown,
    VirtualMic,
    Scrcpy
}

internal sealed record MdnsService(
    string Instance,
    string Type,
    string Address);

internal sealed record PortForward(
    string Serial,
    string Local,
    string Remote,
    string Raw);

internal sealed record RemoteProcess(
    int Pid,
    string Name,
    string Command,
    RemoteProcessKind Kind);

internal static partial class DeviceProbe
{
    public static IReadOnlyList<MdnsService> ParseMdnsServices(string output)
    {
        var records = new List<MdnsService>();
        foreach (var rawLine in Lines(output))
        {
            var parts = SplitWhitespace(rawLine);
            if (parts.Length < 3)
            {
                continue;
            }

            records.Add(new MdnsService(
                string.Join(" ", parts[..^2]),
                parts[^2],
                parts[^1]));
        }

        return records;
    }

    public static IReadOnlyList<PortForward> ParseForwards(string output)
    {
        var records = new List<PortForward>();
        foreach (var rawLine in Lines(output))
        {
            var parts = SplitWhitespace(rawLine);
            if (parts.Length < 3)
            {
                continue;
            }

            records.Add(new PortForward(
                string.Join(" ", parts[..^2]),
                parts[^2],
                parts[^1],
                rawLine));
        }

        return records;
    }

    public static IReadOnlyList<RemoteProcess> ParseProcesses(string output)
    {
        var records = new List<RemoteProcess>();
        var seen = new HashSet<(int Pid, RemoteProcessKind Kind)>();
        foreach (var rawLine in Lines(output))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var firstSpace = IndexOfWhitespace(line, 0);
            var pidText = firstSpace < 0 ? line : line[..firstSpace];
            if (!int.TryParse(
                    pidText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var pid) ||
                pid <= 1)
            {
                continue;
            }

            var remainder = firstSpace < 0 ? "" : line[(firstSpace + 1)..].Trim();
            var nameEnd = IndexOfWhitespace(remainder, 0);
            var name = nameEnd < 0
                ? remainder
                : remainder[..nameEnd];
            var kind = ClassifyProcess(line);
            if (kind == RemoteProcessKind.Unknown ||
                !seen.Add((pid, kind)))
            {
                continue;
            }

            records.Add(new RemoteProcess(
                pid,
                name.Length > 0 ? name : "unknown",
                line,
                kind));
        }

        return records;
    }

    public static IReadOnlyList<string> ParseArtifactNames(string output)
    {
        return Lines(output)
            .Select(line => line.Trim())
            .Where(IsSafeArtifactName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public static bool IsSafeArtifactName(string name)
    {
        return SafeArtifactNameRegex().IsMatch(name);
    }

    public static string? FindInjectionMixMarker(string dump)
    {
        foreach (var rawLine in Lines(dump))
        {
            if (rawLine.Contains(
                    "MIX_ROLE_INJECTOR",
                    StringComparison.OrdinalIgnoreCase) ||
                rawLine.Contains(
                    "targetMixRole=1",
                    StringComparison.OrdinalIgnoreCase) ||
                rawLine.Contains(
                    "targetMixRole: 1",
                    StringComparison.OrdinalIgnoreCase) ||
                MixRoleRegex().IsMatch(rawLine))
            {
                return rawLine.Trim();
            }
        }

        return null;
    }

    public static bool IsScrcpyForward(PortForward forward)
    {
        return forward.Remote.Contains(
            "scrcpy_",
            StringComparison.Ordinal);
    }

    public static bool IsVirtualMicForward(PortForward forward)
    {
        return forward.Remote.Contains(
            "txz_vmic_",
            StringComparison.Ordinal);
    }

    public static bool TryParseTcpPort(string local, out int port)
    {
        port = 0;
        if (!local.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return int.TryParse(
                local["tcp:".Length..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out port) &&
            port is >= 1 and <= 65_535;
    }

    public static string? TryParsePidText(string text)
    {
        var trimmed = text.Trim();
        if (!int.TryParse(
                trimmed,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var pid) ||
            pid <= 1)
        {
            return null;
        }

        return pid.ToString(CultureInfo.InvariantCulture);
    }

    private static RemoteProcessKind ClassifyProcess(string command)
    {
        if (command.Contains(
                "com.txzremote.vmic.Server",
                StringComparison.Ordinal) ||
            command.Contains(
                "/data/local/tmp/txz-vmic-",
                StringComparison.Ordinal))
        {
            return RemoteProcessKind.VirtualMic;
        }

        if (command.Contains(
                "com.genymobile.scrcpy.Server",
                StringComparison.Ordinal) ||
            command.Contains(
                "/data/local/tmp/txz-scrcpy-",
                StringComparison.Ordinal))
        {
            return RemoteProcessKind.Scrcpy;
        }

        return RemoteProcessKind.Unknown;
    }

    private static string[] Lines(string output)
    {
        return output
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
    }

    private static string[] SplitWhitespace(string value)
    {
        return WhitespaceRegex()
            .Split(value.Trim())
            .Where(part => part.Length > 0)
            .ToArray();
    }

    private static int IndexOfWhitespace(string value, int start)
    {
        for (var index = start; index < value.Length; index++)
        {
            if (char.IsWhiteSpace(value[index]))
            {
                return index;
            }
        }

        return -1;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"^txz-(vmic|scrcpy)-[A-Za-z0-9._-]+$")]
    private static partial Regex SafeArtifactNameRegex();

    [GeneratedRegex(
        @"\bMIX_ROLE\s*[:=]\s*1\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MixRoleRegex();
}
