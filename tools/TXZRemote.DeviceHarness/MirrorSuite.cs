using TXZRemote.Core.Protocol;

namespace TXZRemote.DeviceHarness;

internal static class MirrorSuite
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
        ResourceChecks.Add(
            report,
            "mirror.resource",
            context.CheckResource("scrcpy-server"));
        report.Pass(
            "mirror.protocol",
            $"scrcpy server={ScrcpyProtocol.ServerVersion} codec=h264");

        var forwards = await context.ProbeAsync(
            ["forward", "--list"],
            context.Options.Timeout);
        if (!forwards.Ok || forwards.Result is null)
        {
            report.Fail(
                "mirror.forward",
                forwards.Error ?? "adb forward --list 失败");
        }
        else
        {
            var matching = DeviceProbe
                .ParseForwards(forwards.Result.StdoutText)
                .Where(forward =>
                    string.Equals(
                        forward.Serial,
                        device.Serial,
                        StringComparison.Ordinal) &&
                    DeviceProbe.IsScrcpyForward(forward))
                .ToArray();
            if (matching.Length == 0)
            {
                report.Pass(
                    "mirror.forward",
                    $"serial={device.Serial} scrcpy forwards=0");
            }
            else
            {
                foreach (var (forward, index) in matching.Select(
                             (value, index) => (value, index)))
                {
                    report.Warn(
                        $"mirror.forward.{index + 1}",
                        $"existing {forward.Local} -> {forward.Remote}");
                }
            }
        }

        var processProbe = await context.ProbeProcessesAsync(device.Serial);
        if (processProbe.Error is not null)
        {
            report.Fail("mirror.process", processProbe.Error);
        }
        else
        {
            var processes = processProbe.Processes
                .Where(process =>
                    process.Kind == RemoteProcessKind.Scrcpy)
                .ToArray();
            if (processes.Length == 0)
            {
                report.Pass("mirror.process", "no scrcpy server process");
            }
            else
            {
                foreach (var (process, index) in processes.Select(
                             (value, index) => (value, index)))
                {
                    report.Warn(
                        $"mirror.process.{index + 1}",
                        $"pid={process.Pid} {process.Command}");
                }
            }
        }

        var tempFiles = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "ls",
                "-1",
                "/data/local/tmp"
            ],
            context.Options.Timeout);
        if (!tempFiles.Ok || tempFiles.Result is null)
        {
            report.Fail(
                "mirror.temp",
                tempFiles.Error ?? "无法读取 /data/local/tmp");
        }
        else
        {
            var artifacts = DeviceProbe
                .ParseArtifactNames(tempFiles.Result.StdoutText)
                .Where(name => name.StartsWith(
                    "txz-scrcpy-",
                    StringComparison.Ordinal))
                .ToArray();
            if (artifacts.Length == 0)
            {
                report.Pass(
                    "mirror.temp",
                    "no /data/local/tmp/txz-scrcpy-*");
            }
            else
            {
                report.Warn(
                    "mirror.temp",
                    string.Join(", ", artifacts));
            }
        }

        var size = await context.ProbeAsync(
            ["-s", device.Serial, "shell", "wm", "size"],
            context.Options.Timeout);
        if (size.Ok && size.Result is not null)
        {
            report.Pass(
                "mirror.display",
                HarnessText.FirstNonEmptyLine(size.Result.Combined));
        }
        else
        {
            report.Fail(
                "mirror.display",
                size.Error ?? "无法读取设备显示尺寸");
        }
    }
}
