using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;
using Xunit;

namespace TXZRemote.Core.Tests.Commands;

public sealed class MicMuteTests
{
    [Fact]
    public void BuildsAppOpsAndSensorPrivacyCommands()
    {
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "cmd",
                "appops",
                "set",
                "--user",
                "0",
                "--uid",
                "com.txzing.voiceassistant",
                "RECORD_AUDIO",
                "ignore"
            },
            MicMuteCommands.Args(
                MicMuteMode.App,
                " com.txzing.voiceassistant ",
                "S",
                true));
        Assert.Equal(
            new[] { "sensor_privacy", "enable", "0", "microphone" },
            MicMuteCommands.Args(MicMuteMode.Device, string.Empty, "S", true)
                .TakeLast(4)
                .ToArray());
        Assert.Empty(MicMuteCommands.AppModeArgs("com.bad name", "S", "default"));
        Assert.Contains(
            "RECORD_AUDIO",
            MicMuteCommands.QueryArgs(MicMuteMode.App, "com.example", "S"));
    }

    [Fact]
    public void ParsesAppOpsPackageListsAndMuteCoverage()
    {
        Assert.Equal(
            "ignore",
            MicMuteCommands.ParseAppOpsRecordAudioMode(
                "Uid mode: RECORD_AUDIO: ignore\n"));
        Assert.Null(MicMuteCommands.ParseAppOpsRecordAudioMode("No operations."));
        Assert.Equal(
            new[] { "com.a", "com.z" },
            MicMuteCommands.ParsePackageList(
                "package:com.z\npackage:com.a\npackage:com.a\n"));
        Assert.True(MicMuteCommands.ModeBlocksMicrophone("ignore"));
        Assert.False(MicMuteCommands.ModeBlocksMicrophone("foreground"));
        Assert.False(MicMuteCommands.ModeBlocksMicrophone(null));
        Assert.True(MicMuteCommands.Covers(
            true,
            MicMuteMode.Device,
            null,
            "com.example"));
        Assert.True(MicMuteCommands.Covers(
            true,
            MicMuteMode.App,
            "com.example",
            "com.example"));
        Assert.False(MicMuteCommands.Covers(
            true,
            MicMuteMode.App,
            "com.example",
            "com.other"));
        Assert.True(MicMuteCommands.RecordMatchesDevice(null, null));
        Assert.False(MicMuteCommands.RecordMatchesDevice("device|model", null));
        Assert.True(MicMuteCommands.RecordMatchesDevice("device|model", "device|model"));
    }

    [Fact]
    public void BlockingRulesCoverVirtualMicAndDeviceOwnership()
    {
        Assert.Equal(
            "虚拟麦克风运行中，请先停止虚拟麦克风再开启麦克风静音",
            CommandBlockingRules.MicMuteReason(new MicMuteBlockingState(
                false,
                false,
                "target",
                "target",
                true,
                true,
                false,
                MicMuteMode.App,
                "com.example",
                null,
                "device|model")));
        Assert.Equal(
            "静音记录属于另一台设备（device|model），请先切回该设备",
            CommandBlockingRules.MicMuteReason(new MicMuteBlockingState(
                false,
                false,
                "target",
                "target",
                false,
                false,
                true,
                MicMuteMode.App,
                "com.example",
                "device|model",
                "other|model")));
        Assert.Equal(
            "请输入指令内容",
            CommandBlockingRules.BroadcastReason(new BroadcastBlockingState(
                false,
                false,
                "target",
                "target",
                " ",
                "com.txznet.txz.invoke",
                "txznet://template")));
    }
}
