using System.Globalization;
using System.Text.RegularExpressions;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;

namespace TXZRemote.DeviceHarness;

internal static partial class LocationSuite
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (!await context.EnsureAdbAsync())
        {
            return;
        }

        var device = await context.SelectTargetAsync();
        if (device is null)
        {
            return;
        }

        var report = context.Report;
        var settings = context.EnsureSettingsLoaded();

        var sdk = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "getprop",
                "ro.build.version.sdk"
            ],
            context.Options.Timeout);
        if (!sdk.Ok || sdk.Result is null)
        {
            report.Fail(
                "location.sdk",
                sdk.Error ?? "读取 SDK 失败");
        }
        else
        {
            var match = FirstNumberRegex().Match(
                sdk.Result.StdoutText);
            if (!match.Success ||
                !int.TryParse(
                    match.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var sdkValue))
            {
                report.Fail(
                    "location.sdk",
                    $"无法解析 SDK: {sdk.Result.StdoutText.Trim()}");
            }
            else if (MockLocationModel.AndroidVersionSupportsTestProvider(
                         sdk.Result.StdoutText))
            {
                report.Pass(
                    "location.sdk",
                    $"SDK={sdkValue} supports test provider");
            }
            else
            {
                report.Fail(
                    "location.sdk",
                    $"SDK={sdkValue}；test provider 需要 Android 12 / SDK 31+");
            }
        }

        var help = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "cmd",
                "location",
                "help"
            ],
            context.Options.Timeout);
        if (!help.Ok || help.Result is null)
        {
            report.Fail(
                "location.api",
                help.Error ?? "cmd location help 失败");
        }
        else
        {
            var text = help.Result.Combined.ToLowerInvariant();
            var required = new[]
            {
                "add-test-provider",
                "remove-test-provider",
                "set-test-provider-enabled",
                "set-test-provider-location"
            };
            var missing = required
                .Where(command => !text.Contains(
                    command,
                    StringComparison.Ordinal))
                .ToArray();
            if (missing.Length == 0)
            {
                report.Pass(
                    "location.api",
                    "cmd location test-provider API available");
            }
            else
            {
                report.Fail(
                    "location.api",
                    $"缺少命令: {string.Join(", ", missing)}");
            }
        }

        var enabled = await context.ProbeAsync(
            MockLocationModel.IsLocationEnabledArgs(device.Serial),
            context.Options.Timeout);
        if (!enabled.Ok || enabled.Result is null)
        {
            report.Fail(
                "location.enabled",
                enabled.Error ?? "读取定位总开关失败");
        }
        else
        {
            var state = MockLocationModel.ParseLocationEnabled(
                enabled.Result.StdoutText.Length > 0
                    ? enabled.Result.StdoutText
                    : enabled.Result.Combined);
            if (state is null)
            {
                report.Fail(
                    "location.enabled",
                    $"无法解析定位总开关: " +
                    $"{HarnessText.OneLine(enabled.Result.Combined)}");
            }
            else
            {
                report.Pass(
                    "location.enabled",
                    $"enabled={(state.Value ? "true" : "false")}");
            }
        }

        var appOps = await context.ProbeAsync(
            MockLocationModel.AppOpsGetArgs(device.Serial),
            context.Options.Timeout);
        if (!appOps.Ok || appOps.Result is null)
        {
            report.Fail(
                "location.appops",
                appOps.Error ?? "读取 mock_location AppOps 失败");
        }
        else
        {
            var mode = MockLocationModel.ParseMockLocationAppOpsMode(
                appOps.Result.StdoutText.Length > 0
                    ? appOps.Result.StdoutText
                    : appOps.Result.Combined);
            if (mode is null)
            {
                var combined = appOps.Result.Combined;
                if (combined.Contains(
                        "No operations",
                        StringComparison.OrdinalIgnoreCase) ||
                    !combined.Contains(
                        "MOCK_LOCATION",
                        StringComparison.OrdinalIgnoreCase))
                {
                    report.Pass(
                        "location.appops",
                        "uid 2000 MOCK_LOCATION=default（无显式记录）");
                }
                else
                {
                    report.Fail(
                        "location.appops",
                        $"无法解析 MOCK_LOCATION: " +
                        HarnessText.OneLine(combined));
                }
            }
            else if (string.Equals(
                         mode,
                         "allow",
                         StringComparison.Ordinal))
            {
                report.Warn(
                    "location.appops",
                    "uid 2000 MOCK_LOCATION=allow；可能是残留，也可能是其他工具设置");
            }
            else
            {
                report.Pass(
                    "location.appops",
                    $"uid 2000 MOCK_LOCATION={mode}");
            }
        }

        var providers = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "dumpsys",
                "location"
            ],
            context.Options.Timeout);
        if (!providers.Ok || providers.Result is null)
        {
            report.Fail(
                "location.providers",
                providers.Error ?? "dumpsys location 失败");
        }
        else
        {
            var lower = providers.Result.Combined.ToLowerInvariant();
            var gps = lower.Contains("gps", StringComparison.Ordinal);
            var fused = lower.Contains("fused", StringComparison.Ordinal);
            if (gps && fused)
            {
                report.Pass(
                    "location.providers",
                    "dumpsys location 包含 gps / fused");
            }
            else
            {
                report.Warn(
                    "location.providers",
                    $"dumpsys location gps={gps} fused={fused}");
            }
        }

        var preview = MockLocationModel.SetProviderLocationArgs(
            device.Serial,
            MockLocationProvider.Gps,
            new MockLocationCoordinate(22.5431, 114.0579),
            5);
        if (preview.Length > 0)
        {
            report.Pass(
                "location.preview",
                context.Adb.Display(preview));
        }
        else
        {
            report.Fail(
                "location.preview",
                "SetProviderLocationArgs 返回空命令");
        }

        var stableKey = AdbDeviceModel.StableKey(device);
        var mockStates = settings.Value.MockLocationStates ??
            new Dictionary<string, TXZRemote.Core.Settings.StoredMockLocationState>();
        if (mockStates.TryGetValue(
                stableKey,
                out var record))
        {
            report.Warn(
                "location.restore",
                $"stableKey={stableKey} provider={record.Provider} " +
                $"providerRemoved={record.ProviderRemoved} " +
                $"serial={record.Serial ?? ""}");
        }
        else
        {
            report.Pass(
                "location.restore",
                $"stableKey={stableKey} 无待恢复记录");
        }
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstNumberRegex();
}
