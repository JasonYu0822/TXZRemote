using TXZRemote.Core.Domain;
using TXZRemote.Core.Logging;
using Xunit;

namespace TXZRemote.Core.Tests.Logging;

public sealed class LogcatTests
{
    private static readonly string[] TargetArgs =
    {
        "-s",
        "device-1",
        "shell",
        "echo",
        "ok"
    };

    [Fact]
    public void ExposesSerialOnlyWhenCaptureIsAllowed()
    {
        Assert.Equal(
            "device-1",
            Logcat.AvailableSerial(true, false, true, "device-1"));
        Assert.Null(Logcat.AvailableSerial(false, false, true, "device-1"));
    }

    [Fact]
    public void RecognizesTargetedCommandsButNotGlobalOrNestedLogcatCommands()
    {
        Assert.True(Logcat.IsTargetedAdbArgs(TargetArgs));
        Assert.False(Logcat.IsTargetedAdbArgs(new[] { "devices", "-l" }));
        Assert.False(Logcat.IsTargetedAdbArgs(
            new[] { "-s", "device-1", "shell", "logcat", "-d" }));
    }

    [Fact]
    public void NeverCapturesWhenOptionIsDisabled()
    {
        Assert.Null(Logcat.TargetedSerial(
            false,
            false,
            true,
            "device-1",
            TargetArgs));
    }

    [Fact]
    public void OnlyCapturesTargetedOperationsOnSelectedDevice()
    {
        Assert.Equal(
            "device-1",
            Logcat.TargetedSerial(true, false, true, "device-1", TargetArgs));
        Assert.Null(Logcat.TargetedSerial(
            true,
            false,
            true,
            "device-1",
            new[] { "devices", "-l" }));
        Assert.Null(Logcat.TargetedSerial(
            true,
            false,
            true,
            "device-1",
            new[] { "-s", "other-device", "shell", "echo", "ok" }));
    }

    [Fact]
    public void AvoidsSecondLogcatWhileRunningLogcatCommand()
    {
        Assert.Null(Logcat.TargetedSerial(
            true,
            false,
            true,
            "device-1",
            new[] { "-s", "device-1", "shell", "logcat", "-d", "-t", "20" }));
    }

    [Fact]
    public void BuildsBoundedLogcatCommand()
    {
        Assert.Equal(
            new[]
            {
                "-s",
                "device-1",
                "shell",
                "logcat",
                "-d",
                "-t",
                "200",
                "-v",
                "threadtime"
            },
            Logcat.Args("device-1"));
    }

    [Fact]
    public void FormatsSuccessfulAndFailedOutput()
    {
        Assert.Contains(
            "line one\nline two",
            Logcat.FormatSection(new LogcatOutput(true, 0, "line one\nline two\n")));
        Assert.Contains(
            "读取失败",
            Logcat.FormatSection(new LogcatOutput(false, 1, "permission denied")));
    }

    [Fact]
    public void KeepsMostRecentTextWhenTruncating()
    {
        var oldText = string.Concat(
            Enumerable.Repeat("old", Logcat.TextLimit / 3));
        var output = Logcat.FormatSection(new LogcatOutput(
            true,
            0,
            oldText + "latest-tail"));

        Assert.Contains("较早内容已截断", output);
        Assert.EndsWith("latest-tail", output);
        Assert.True(output.Length < Logcat.TextLimit + 100);
    }

    [Fact]
    public void QueueGateBoundsConcurrentCaptures()
    {
        var gate = new LogcatQueueGate();
        Assert.True(gate.TryBegin());
        Assert.True(gate.TryBegin());
        Assert.True(gate.TryBegin());
        Assert.False(gate.TryBegin());
        Assert.Equal(3, gate.ActiveCount);
        gate.Complete();
        Assert.True(gate.TryBegin());
        Assert.Equal(3, gate.ActiveCount);
        Assert.Equal(
            "--- logcat 未读取 ---\n等待中的 logcat 请求过多",
            Logcat.QueueFullSection);
    }

    [Fact]
    public void UsesSuccessAndErrorAsDefaultLogCaptureLevels()
    {
        Assert.False(Logcat.ShouldCaptureForLog(LogLevel.Info));
        Assert.True(Logcat.ShouldCaptureForLog(LogLevel.Success));
        Assert.False(Logcat.ShouldCaptureForLog(LogLevel.Warning));
        Assert.True(Logcat.ShouldCaptureForLog(LogLevel.Error));
        Assert.True(Logcat.ShouldCaptureForLog(LogLevel.Warning, true));
        Assert.False(Logcat.ShouldCaptureForLog(LogLevel.Error, false));
        Assert.Null(Logcat.SerialForLog(
            LogLevel.Warning,
            null,
            true,
            false,
            true,
            "device-1"));
        Assert.Equal(
            "device-1",
            Logcat.SerialForLog(
                LogLevel.Success,
                null,
                true,
                false,
                true,
                "device-1"));
    }
}
