using TXZRemote.Core.Devices;

namespace TXZRemote.DeviceHarness;

internal static class AdbSuite
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (!await context.EnsureAdbAsync())
        {
            return;
        }

        var report = context.Report;
        var probe = await context.ProbeAsync(
            ["devices", "-l"],
            context.Options.Timeout);
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail("adb.devices", probe.Error ?? "adb devices -l 失败");
            return;
        }

        report.Pass("adb.devices.command", probe.Result.Command);
        var devices = AdbDeviceModel.Parse(probe.Result.StdoutText);
        if (devices.Count == 0)
        {
            report.Fail(
                "adb.devices",
                "adb devices -l 没有返回任何设备（不是 PASS）");
            report.ForceExitCode(2);
            return;
        }

        var online = devices
            .Where(AdbDeviceModel.IsOnline)
            .ToArray();
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            var detail = DescribeDevice(device);
            if (AdbDeviceModel.IsOnline(device))
            {
                report.Pass($"adb.device.{index + 1}", detail);
            }
            else
            {
                report.Warn($"adb.device.{index + 1}", detail);
            }
        }

        if (online.Length == 0)
        {
            report.Fail(
                "adb.online",
                "没有任何状态为 device 的在线设备");
            report.ForceExitCode(2);
            return;
        }

        report.Pass(
            "adb.online",
            $"{online.Length}/{devices.Count} 台在线");

        if (context.Options.Serial is not null)
        {
            var selected = devices.FirstOrDefault(
                device => string.Equals(
                    device.Serial,
                    context.Options.Serial,
                    StringComparison.Ordinal));
            if (selected is null || !AdbDeviceModel.IsOnline(selected))
            {
                report.Fail(
                    "adb.selected",
                    $"指定 serial 不在线或不存在: {context.Options.Serial}");
                report.ForceExitCode(2);
                return;
            }

            report.Pass("adb.selected", DescribeDevice(selected));
        }
    }

    private static string DescribeDevice(TXZRemote.Core.Domain.AdbDevice device)
    {
        return $"serial={device.Serial} state={device.State} " +
            $"stableKey={AdbDeviceModel.StableKey(device)} " +
            $"model={device.Model ?? ""} product={device.Product ?? ""} " +
            $"device={device.Device ?? ""} transport={device.TransportId ?? ""}";
    }
}
