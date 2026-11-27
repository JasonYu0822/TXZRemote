using System.Globalization;
using System.Text.RegularExpressions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Location;

public sealed record StoredMockLocationState(
    MockLocationProvider Provider,
    MockLocationPlace Place,
    double Accuracy,
    string? Serial,
    bool? LocationEnabledOriginally,
    string? MockLocationAppOpsOriginally,
    bool? ProviderRemoved,
    DateTimeOffset UpdatedAt);

public sealed record MockLocationTargetSwitchInput(
    bool Active,
    bool CleanupPending,
    string? ProtectedStableKey,
    string? CurrentSerial,
    string RequestedSerial,
    string? RequestedStableKey);

public sealed record MockLocationProtectedStableKeyInput(
    bool Active,
    bool CleanupPending,
    string? SelectedStableKey,
    string? AppliedStableKey,
    IEnumerable<string> StoredStableKeys);

public sealed class MockLocationAddressLookupState
{
    private int generation;

    public bool Resolving { get; private set; }

    public int Begin()
    {
        generation += 1;
        Resolving = true;
        return generation;
    }

    public void Cancel()
    {
        generation += 1;
        Resolving = false;
    }

    public bool Finish(int requestGeneration)
    {
        if (requestGeneration != generation)
        {
            return false;
        }

        Resolving = false;
        return true;
    }
}

public static class MockLocationModel
{
    public static readonly MockLocationProvider DefaultProvider = MockLocationProvider.Gps;
    public const double DefaultAccuracy = 5;

    private static readonly Regex FirstNumber = new(@"\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex AppOpsWhitespace = new(@"\s", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValidCoordinate(MockLocationCoordinate coordinate)
    {
        return double.IsFinite(coordinate.Latitude)
            && double.IsFinite(coordinate.Longitude)
            && coordinate.Latitude >= -90
            && coordinate.Latitude <= 90
            && coordinate.Longitude >= -180
            && coordinate.Longitude <= 180;
    }

    public static string FormatCoordinate(MockLocationCoordinate coordinate)
    {
        return string.Concat(
            coordinate.Latitude.ToString("F7", CultureInfo.InvariantCulture),
            ",",
            coordinate.Longitude.ToString("F7", CultureInfo.InvariantCulture));
    }

    public static string FormatAccuracy(double accuracy)
    {
        return accuracy.ToString("F1", CultureInfo.InvariantCulture);
    }

    public static bool IsValidAccuracy(double accuracy)
    {
        return double.IsFinite(accuracy) && accuracy >= 1 && accuracy <= 1_000;
    }

    public static string PlaceId(MockLocationPlace place)
    {
        return string.Concat(place.Name, "|", FormatCoordinate(place.Coordinate));
    }

    public static string ProviderTitle(MockLocationProvider provider)
    {
        return provider == MockLocationProvider.Gps ? "GPS" : "融合定位";
    }

    public static string ProviderDetail(MockLocationProvider provider)
    {
        return provider == MockLocationProvider.Gps
            ? "优先兼容 LocationManager 的 GPS 监听"
            : "部分应用只监听 fused location";
    }

    public static bool AndroidVersionSupportsTestProvider(string output)
    {
        var match = FirstNumber.Match(output);
        if (!match.Success)
        {
            return true;
        }

        if (!int.TryParse(
                match.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var version))
        {
            return true;
        }

        return version >= 31;
    }

    public static string[] IsLocationEnabledArgs(string serial)
    {
        var prefix = ShellPrefix(serial);
        return prefix is null
            ? []
            : [.. prefix, "cmd", "location", "is-location-enabled"];
    }

    public static string[] SetLocationEnabledArgs(string serial, bool enabled)
    {
        var prefix = ShellPrefix(serial);
        return prefix is null
            ? []
            : [.. prefix, "cmd", "location", "set-location-enabled", enabled ? "true" : "false"];
    }

    public static string[] AppOpsGetArgs(string serial)
    {
        var prefix = ShellPrefix(serial);
        return prefix is null
            ? []
            : [.. prefix, "appops", "get", "2000", "android:mock_location"];
    }

    public static string[] AppOpsSetArgs(string serial, string mode)
    {
        var prefix = ShellPrefix(serial);
        var trimmedMode = mode.Trim();
        if (prefix is null || trimmedMode.Length == 0 || AppOpsWhitespace.IsMatch(trimmedMode))
        {
            return [];
        }

        return [.. prefix, "appops", "set", "2000", "android:mock_location", trimmedMode];
    }

    public static string[] AddTestProviderArgs(string serial, MockLocationProvider provider)
    {
        return ProviderCommand(serial, "add-test-provider", provider);
    }

    public static string[] SetProviderEnabledArgs(
        string serial,
        MockLocationProvider provider,
        bool enabled)
    {
        return ProviderCommand(
            serial,
            "set-test-provider-enabled",
            provider,
            [enabled ? "true" : "false"]
        );
    }

    public static string[] SetProviderLocationArgs(
        string serial,
        MockLocationProvider provider,
        MockLocationCoordinate coordinate,
        double accuracy)
    {
        if (!IsValidCoordinate(coordinate) || !IsValidAccuracy(accuracy))
        {
            return [];
        }

        return ProviderCommand(
            serial,
            "set-test-provider-location",
            provider,
            ["--location", FormatCoordinate(coordinate), "--accuracy", FormatAccuracy(accuracy)]
        );
    }

    public static string[] RemoveTestProviderArgs(string serial, MockLocationProvider provider)
    {
        return ProviderCommand(serial, "remove-test-provider", provider);
    }

    public static bool? ParseLocationEnabled(string output)
    {
        var token = output
            .Trim()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.ToLowerInvariant();

        return token switch
        {
            "true" => true,
            "false" => false,
            _ => null
        };
    }

    public static string? ParseMockLocationAppOpsMode(string output)
    {
        const string marker = "MOCK_LOCATION:";

        foreach (var rawLine in output.Split(
                     new[] { "\r\n", "\n" },
                     StringSplitOptions.None))
        {
            var line = rawLine.Trim();
            var index = line.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            var rest = line[(index + marker.Length)..].Trim();
            var mode = rest
                .Split(new[] { ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(mode))
            {
                return mode.ToLowerInvariant();
            }
        }

        return null;
    }

    public static bool OutputIndicatesMissingProvider(string output)
    {
        var lower = output.ToLowerInvariant();
        string[] markers =
        [
            "unknown provider",
            "provider not found",
            "no such provider",
            "cannot find provider",
            "provider does not exist"
        ];

        return markers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    public static MockLocationCoordinate MapKitToWgs84(MockLocationCoordinate coordinate)
    {
        return coordinate;
    }

    public static MockLocationCoordinate Wgs84ToMapKit(MockLocationCoordinate coordinate)
    {
        return coordinate;
    }

    public static bool BlocksTargetSwitch(MockLocationTargetSwitchInput input)
    {
        if (!input.Active
            && !input.CleanupPending
            && input.ProtectedStableKey is null)
        {
            return false;
        }

        if (input.ProtectedStableKey is not null
            && string.Equals(
                input.RequestedStableKey,
                input.ProtectedStableKey,
                StringComparison.Ordinal))
        {
            return false;
        }

        return !string.Equals(
            input.RequestedSerial,
            input.CurrentSerial,
            StringComparison.Ordinal);
    }

    public static string? ProtectedStableKey(MockLocationProtectedStableKeyInput input)
    {
        var stored = new HashSet<string>(input.StoredStableKeys, StringComparer.Ordinal);

        if (input.AppliedStableKey is not null && stored.Contains(input.AppliedStableKey))
        {
            return input.AppliedStableKey;
        }

        if (input.SelectedStableKey is not null && stored.Contains(input.SelectedStableKey))
        {
            return input.SelectedStableKey;
        }

        if (input.Active || input.CleanupPending)
        {
            return input.AppliedStableKey ?? input.SelectedStableKey;
        }

        return stored.Count == 1 ? stored.First() : null;
    }

    public static MockLocationPlace MakePlace(
        string name,
        string address,
        MockLocationCoordinate coordinate)
    {
        return new MockLocationPlace(name, address, coordinate);
    }

    private static string[]? ShellPrefix(string serial)
    {
        var value = serial.Trim();
        return value.Length == 0 ? null : ["-s", value, "shell"];
    }

    private static string[] ProviderCommand(
        string serial,
        string action,
        MockLocationProvider provider,
        string[]? trailing = null)
    {
        var prefix = ShellPrefix(serial);
        if (prefix is null)
        {
            return [];
        }

        var providerName = provider == MockLocationProvider.Gps ? "gps" : "fused";
        if (trailing is null || trailing.Length == 0)
        {
            return
            [
                .. prefix,
                "cmd",
                "location",
                "providers",
                action,
                providerName
            ];
        }

        return
        [
            .. prefix,
            "cmd",
            "location",
            "providers",
            action,
            providerName,
            .. trailing
        ];
    }
}
