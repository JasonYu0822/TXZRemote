namespace TXZRemote.DeviceHarness;

internal static class HarnessRunner
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (context.Options.Execute &&
            !string.Equals(
                context.Options.Suite,
                "cleanup",
                StringComparison.Ordinal))
        {
            context.Report.Warn(
                "execute.scope",
                $"--execute 对 suite={context.Options.Suite} 不执行设备变更；" +
                "该 suite 只做真实只读预检");
        }

        switch (context.Options.Suite)
        {
            case "adb":
                await AdbSuite.RunAsync(context);
                break;
            case "pair":
                await PairSuite.RunAsync(context);
                break;
            case "broadcast":
                await BroadcastSuite.RunAsync(context);
                break;
            case "vmic":
                await VirtualMicSuite.RunAsync(context);
                break;
            case "mirror":
                await MirrorSuite.RunAsync(context);
                break;
            case "location":
                await LocationSuite.RunAsync(context);
                break;
            case "cleanup":
                await CleanupSuite.RunAsync(context);
                break;
            default:
                context.Report.Fail(
                    "suite.unknown",
                    $"未实现的 suite: {context.Options.Suite}");
                break;
        }
    }
}
