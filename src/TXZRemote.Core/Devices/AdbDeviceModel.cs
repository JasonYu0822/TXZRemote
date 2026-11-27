using System.Text.RegularExpressions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Devices;

public static class AdbDeviceModel
{
    private static readonly Regex LongFieldPattern = new(
        @"^(?<key>\p{L}[\p{L}\p{N}_]*):(?<value>.*)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex DeviceLineBreakPattern = new(
        @"\r?\n",
        RegexOptions.CultureInvariant);

    private static readonly Regex DeviceTokenSeparatorPattern = new(
        @"[ \t]+",
        RegexOptions.CultureInvariant);

    public static IReadOnlyList<AdbDevice> Parse(string output)
    {
        var devices = new List<AdbDevice>();

        foreach (var rawLine in DeviceLineBreakPattern.Split(output))
        {
            if (rawLine.Length == 0 ||
                rawLine.StartsWith("List of devices", StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = DeviceTokenSeparatorPattern
                .Split(rawLine)
                .Where(token => token.Length > 0)
                .ToArray();
            if (tokens.Length < 2)
            {
                continue;
            }

            var info = new Dictionary<string, string>(StringComparer.Ordinal);
            var end = tokens.Length;
            while (end > 0)
            {
                var match = LongFieldPattern.Match(tokens[end - 1]);
                if (!match.Success)
                {
                    break;
                }

                info[match.Groups["key"].Value] = match.Groups["value"].Value;
                end -= 1;
            }

            if (end < 2)
            {
                continue;
            }

            var state = tokens[end - 1];
            var serial = string.Join(" ", tokens.Take(end - 1));
            if (serial.Length == 0)
            {
                continue;
            }

            devices.Add(new AdbDevice(
                serial,
                state,
                GetInfo(info, "product"),
                GetInfo(info, "model"),
                GetInfo(info, "device"),
                GetInfo(info, "transport_id")));
        }

        return devices;
    }

    public static bool IsOnline(AdbDevice device)
    {
        return string.Equals(device.State, "device", StringComparison.Ordinal);
    }

    public static bool IsWireless(AdbDevice device)
    {
        return device.Serial.IndexOf(':') >= 0 ||
            device.Serial.EndsWith("_adb-tls-connect._tcp", StringComparison.Ordinal);
    }

    public static string DisplayName(AdbDevice device)
    {
        var raw = device.Model ?? device.Device ?? device.Product ?? device.Serial;
        return raw.Replace("_", " ", StringComparison.Ordinal);
    }

    public static string SecondaryName(AdbDevice device)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(device.Product))
        {
            parts.Add(device.Product);
        }

        if (!string.IsNullOrEmpty(device.Device) &&
            !string.Equals(device.Device, device.Product, StringComparison.Ordinal))
        {
            parts.Add(device.Device);
        }

        if (!string.IsNullOrEmpty(device.TransportId))
        {
            parts.Add($"t{device.TransportId}");
        }

        return parts.Count > 0 ? string.Join("，", parts) : device.Serial;
    }

    public static string StableKey(AdbDevice device)
    {
        var modelName = device.Model ?? device.Product ?? string.Empty;
        var codename = device.Device ?? string.Empty;
        return modelName.Length == 0 && codename.Length == 0
            ? $"serial:{device.Serial}"
            : $"{codename}|{modelName}";
    }

    public static string? ResolveTargetSerial(
        IReadOnlyList<AdbDevice> devices,
        string? selectedSerial)
    {
        if (selectedSerial is not null)
        {
            var selected = devices.FirstOrDefault(
                device => string.Equals(device.Serial, selectedSerial, StringComparison.Ordinal));
            return selected is not null && IsOnline(selected) ? selected.Serial : null;
        }

        return devices.FirstOrDefault(IsOnline)?.Serial;
    }

    public static string? AutoSelectedSerial(
        IReadOnlyList<AdbDevice> devices,
        string? selectedSerial,
        string? preservingStableKey = null)
    {
        if (preservingStableKey is not null)
        {
            var matching = devices.FirstOrDefault(
                device => string.Equals(
                        StableKey(device),
                        preservingStableKey,
                        StringComparison.Ordinal) &&
                    IsOnline(device));
            return matching is not null ? matching.Serial : selectedSerial;
        }

        if (selectedSerial is not null)
        {
            var selected = devices.FirstOrDefault(
                device => string.Equals(device.Serial, selectedSerial, StringComparison.Ordinal));
            if (selected is not null && IsOnline(selected))
            {
                return selectedSerial;
            }
        }

        return devices.FirstOrDefault(IsOnline)?.Serial;
    }

    public static string? ReconciledSelection(
        IReadOnlyList<AdbDevice> devices,
        string? selectedSerial,
        string? selectedStableKey)
    {
        if (selectedSerial is null)
        {
            return null;
        }

        if (devices.Any(
                device => string.Equals(device.Serial, selectedSerial, StringComparison.Ordinal)))
        {
            return selectedSerial;
        }

        if (selectedStableKey is null)
        {
            return selectedSerial;
        }

        var matches = devices
            .Where(device => string.Equals(
                StableKey(device),
                selectedStableKey,
                StringComparison.Ordinal))
            .ToArray();
        return matches.Length == 1 ? matches[0].Serial : selectedSerial;
    }

    private static string? GetInfo(IReadOnlyDictionary<string, string> info, string key)
    {
        return info.TryGetValue(key, out var value) ? value : null;
    }
}
