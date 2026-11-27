using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.Adb;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Adb;

public sealed class AdbRunnerTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(),
        $"txzremote-adb-tests-{Guid.NewGuid():N}");

    public AdbRunnerTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public void CustomPathWinsAndIsReported()
    {
        var adb = Path.Combine(root, "adb.exe");
        File.WriteAllBytes(adb, [0x4d, 0x5a]);

        var runner = new AdbRunner();
        runner.Configure(AdbMode.Custom, adb);

        Assert.Equal(adb, runner.BinaryPath);
        Assert.Equal("指定文件", runner.SourceName);
        Assert.Null(runner.OverrideProblem);
    }

    [Fact]
    public void InvalidCustomPathFallsBackAndKeepsProblem()
    {
        var runner = new AdbRunner();
        runner.ConfigureBundledPath(Path.Combine(root, "missing-bundled.exe"));
        runner.Configure(AdbMode.Custom, Path.Combine(root, "missing-adb.exe"));

        Assert.Null(runner.BinaryPath);
        Assert.Equal("该路径不存在", runner.OverrideProblem);
    }

    [Fact]
    public void ExistingNonExeCustomFileIsAcceptedLikeSourceBaseline()
    {
        var file = Path.Combine(root, "adb.txt");
        File.WriteAllText(file, "not adb");

        var runner = new AdbRunner();
        runner.Configure(AdbMode.Custom, file);

        Assert.Equal(file, runner.BinaryPath);
        Assert.Null(runner.OverrideProblem);
    }

    [Fact]
    public void DisplayQuotesOnlyUnsafeTokens()
    {
        var adb = Path.Combine(root, "adb.exe");
        File.WriteAllBytes(adb, [0x4d, 0x5a]);

        var runner = new AdbRunner();
        runner.Configure(AdbMode.Custom, adb);

        Assert.Equal(
            "adb.exe -s serial shell am broadcast -a com.example -d \"txznet://host/path?text=你好\"",
            runner.Display(
            [
                "-s",
                "serial",
                "shell",
                "am",
                "broadcast",
                "-a",
                "com.example",
                "-d",
                "txznet://host/path?text=你好"
            ]));
    }

    [Fact]
    public async Task MissingBinaryThrowsNotFound()
    {
        var runner = new AdbRunner();
        runner.ConfigureBundledPath(Path.Combine(root, "none.exe"));
        runner.Configure(AdbMode.Custom, Path.Combine(root, "missing.exe"));

        var error = await Assert.ThrowsAsync<AdbException>(
            () => runner.RunAsync(["version"], TimeSpan.FromSeconds(1), CancellationToken.None));

        Assert.Equal(AdbErrorKind.NotFound, error.Kind);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch
        {
        }
    }
}
