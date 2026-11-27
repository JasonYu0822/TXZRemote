using TXZRemote.Core.Commands;

namespace TXZRemote.DeviceHarness;

internal static class BroadcastSuite
{
    private const string DefaultAction = "com.txznet.txz.invoke";
    private const string DefaultUri =
        "txznet://com.txznet.txz/comm.asr.startWithRawText";
    private const string DefaultPackage = "com.txzing.voiceassistant";
    private const string ExampleVoice = "打开空调";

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
        var dataUri = AdbCommandBuilder.MakeDataUri(
            DefaultUri,
            ExampleVoice,
            encodeAsPercent: false);
        var args = AdbCommandBuilder.BroadcastArgs(
            DefaultAction,
            dataUri,
            extra: "",
            device.Serial);
        var commandValid =
            args.Length == 9 &&
            args[0] == "-s" &&
            args[1] == device.Serial &&
            args[2] == "shell" &&
            args[3] == "am" &&
            args[4] == "broadcast" &&
            args[5] == "-a" &&
            args[6] == DefaultAction &&
            args[7] == "-d" &&
            args[8] == dataUri;
        if (commandValid)
        {
            report.Pass(
                "broadcast.command",
                context.Adb.Display(args));
        }
        else
        {
            report.Fail(
                "broadcast.command",
                "BroadcastArgs 结构与预期不符");
        }

        report.Pass(
            "broadcast.uri",
            $"uri={dataUri} encoding=argument-list");

        var am = await context.ProbeAsync(
            ["-s", device.Serial, "shell", "which", "am"],
            context.Options.Timeout);
        if (am.Ok && am.Result is not null)
        {
            report.Pass(
                "broadcast.am",
                HarnessText.FirstNonEmptyLine(am.Result.StdoutText));
        }
        else
        {
            report.Fail("broadcast.am", am.Error ?? "设备缺少 am 命令");
        }

        var resolve = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "cmd",
                "package",
                "resolve-activity",
                "--brief",
                DefaultPackage
            ],
            context.Options.Timeout);
        if (!resolve.Ok || resolve.Result is null)
        {
            report.Fail(
                "broadcast.target",
                resolve.Error ?? $"无法解析 {DefaultPackage}");
        }
        else
        {
            var component = resolve.Result.StdoutText
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(line => line.Trim())
                .LastOrDefault(line => line.Contains('/', StringComparison.Ordinal));
            if (component is null)
            {
                report.Fail(
                    "broadcast.target",
                    $"未解析到启动 Activity: {DefaultPackage} | " +
                    $"{HarnessText.OneLine(resolve.Result.Combined)}");
            }
            else
            {
                report.Pass(
                    "broadcast.target",
                    $"package={DefaultPackage} component={component}");
            }
        }

        var sdk = await context.ProbeAsync(
            [
                "-s",
                device.Serial,
                "shell",
                "getprop",
                "ro.build.version.sdk"
            ],
            context.Options.Timeout);
        if (sdk.Ok && sdk.Result is not null)
        {
            report.Pass(
                "broadcast.device",
                $"shell responsive; sdk={sdk.Result.StdoutText.Trim()}");
        }
        else
        {
            report.Fail(
                "broadcast.device",
                sdk.Error ?? "设备 shell 无响应");
        }
    }
}
