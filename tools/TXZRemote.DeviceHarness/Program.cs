using System.Text;

namespace TXZRemote.DeviceHarness;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        TrySetUtf8Output();

        var parsed = HarnessOptions.Parse(args);
        if (parsed.ShowHelp)
        {
            Console.WriteLine(HarnessOptions.Usage);
            return 0;
        }

        if (parsed.Error is not null)
        {
            Console.WriteLine(
                $"FAIL  arguments | {HarnessText.OneLine(parsed.Error)} / " +
                "使用 --help 查看参数");
            Console.WriteLine(
                "SUMMARY suite=unknown pass=0 warn=0 fail=1 exit=2");
            return 2;
        }

        var options = parsed.Options!;
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        var report = new HarnessReport(options);
        report.WriteHeader();
        var exitCode = 3;
        try
        {
            var context = new HarnessContext(
                options,
                report,
                cancellation.Token);
            await HarnessRunner.RunAsync(context);
            exitCode = report.CalculateExitCode();
        }
        catch (OperationCanceledException)
        {
            report.Fail("harness.cancelled", "操作已取消");
            exitCode = 3;
        }
        catch (Exception error)
        {
            report.Fail(
                "harness.exception",
                $"{error.GetType().Name}: {error.Message}");
            exitCode = 3;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }

        report.WriteSummary(exitCode);
        return exitCode;
    }

    private static void TrySetUtf8Output()
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch (IOException)
        {
        }
        catch (PlatformNotSupportedException)
        {
        }
    }
}
