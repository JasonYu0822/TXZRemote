using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;
using Xunit;

namespace TXZRemote.Core.Tests.Commands;

public sealed class CommandConstructionTests
{
    [Fact]
    public void BuildsBroadcastAndTargetPrefixedArguments()
    {
        const string action = "com.txznet.txz.invoke";
        const string uri = "txznet://host?打开空调";

        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "am",
                "broadcast",
                "-a",
                action,
                "-d",
                uri
            },
            AdbCommandBuilder.BroadcastArgs(action, uri, string.Empty, "S"));
        Assert.Equal(
            new[] { "--user", "0" },
            AdbCommandBuilder.BroadcastArgs(action, uri, "--user 0", null)
                .TakeLast(2)
                .ToArray());
        Assert.Equal(
            new[] { "devices" },
            AdbCommandBuilder.CommandArgsFor("devices", "S"));
        Assert.Equal(
            new[] { "-s", "S", "reboot" },
            AdbCommandBuilder.CommandArgsFor("reboot", "S"));
        Assert.Equal(
            new[] { "shell", "getprop" },
            AdbCommandBuilder.CommandArgsFor("shell getprop", null));
        Assert.Empty(AdbCommandBuilder.CommandArgsFor("   ", null));
    }

    [Fact]
    public void BuildsQuickActionAndRemoteKeyCommands()
    {
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "am",
                "broadcast",
                "-a",
                "com.txznet.txz.invoke",
                "-d",
                "txznet://com.txznet.txz/comm.power.ENTER_REVERSE"
            },
            DeviceToolCommands.QuickActionArgs(QuickActionId.EnterReverse, "S"));
        Assert.Equal(
            new[]
            {
                "-s",
                "S",
                "shell",
                "touch",
                "/sdcard/txz/log_enable_file"
            },
            DeviceToolCommands.QuickActionArgs(QuickActionId.EnableTxzLog, "S"));
        Assert.Empty(DeviceToolCommands.QuickActionArgs(QuickActionId.ClearVoice, null));
        Assert.Equal(16, DeviceToolCommands.RemoteKeys.Count);
        Assert.Equal(7, DeviceToolCommands.QuickActions.Count);
        Assert.Equal(
            "开始倒车",
            DeviceToolCommands.QuickActions[0].Title);
        Assert.True(
            DeviceToolCommands.QuickActions.Single(
                action => action.Id == QuickActionId.ClearVoice).Destructive);
        Assert.Equal(
            new[] { "-s", "S", "shell", "input", "keyevent", "3" },
            DeviceToolCommands.RemoteKeyArgs(RemoteKeyId.Home, "S"));
        Assert.Equal(
            "85",
            DeviceToolCommands.RemoteKeyArgs(RemoteKeyId.MediaPlayPause, "S").Last());
        Assert.Empty(DeviceToolCommands.RemoteKeyArgs(RemoteKeyId.Back, null));
    }

    [Fact]
    public void EncodesCallJsonInOriginalFieldOrder()
    {
        var incoming = DeviceToolCommands.CallEventArgs(
            CallEventKind.Incoming,
            "中国移动",
            "10086",
            "S");
        var joined = string.Join(" ", incoming);
        Assert.Contains("txz.call.notifyIncoming?", joined);
        Assert.Contains(
            "%7B%22asr%22%3Atrue%2C%22name%22%3A%22%E4%B8%AD%E5%9B%BD%E7%A7%BB%E5%8A%A8%22",
            joined);
        Assert.Empty(DeviceToolCommands.CallEventArgs(
            CallEventKind.MakeCall,
            string.Empty,
            " ",
            "S"));
        Assert.Contains(
            "txz.call.notifyOffhook",
            string.Join(" ", DeviceToolCommands.CallEventArgs(
                CallEventKind.Offhook,
                string.Empty,
                string.Empty,
                "S")));
        Assert.Contains(
            "txz.call.notifyIdle",
            string.Join(" ", DeviceToolCommands.CallEventArgs(
                CallEventKind.Idle,
                string.Empty,
                " ",
                "S")));
    }

    [Fact]
    public void AddsActionableDeviceToolBlockingMessages()
    {
        Assert.Equal(
            "ADB 不可用，请检查连接环境",
            CommandBlockingRules.DeviceToolReason(new DeviceToolState(
                true,
                false,
                null,
                null)));
        Assert.Equal(
            "设备已离线，连接后自动选择可用设备",
            CommandBlockingRules.DeviceToolReason(new DeviceToolState(
                false,
                false,
                "phone",
                null)));
        Assert.Equal(
            "请先连接设备",
            CommandBlockingRules.DeviceToolReason(new DeviceToolState(
                false,
                false,
                null,
                null)));
        Assert.Equal(
            "Action 不能为空",
            CommandBlockingRules.BroadcastReason(new BroadcastBlockingState(
                false,
                false,
                "target",
                "target",
                "voice",
                " ",
                "txznet://template")));
        Assert.Equal("›", LogLevelSymbols.For(LogLevel.Info));
        Assert.Equal("✓", LogLevelSymbols.For(LogLevel.Success));
        Assert.Equal("!", LogLevelSymbols.For(LogLevel.Warning));
        Assert.Equal("✕", LogLevelSymbols.For(LogLevel.Error));
    }

    [Fact]
    public void ValidatesPairAndConnectBlockers()
    {
        Assert.Equal(
            "请填写设备弹窗里的 6 位配对码",
            CommandBlockingRules.PairReason(new PairBlockingState(
                false,
                false,
                "192.168.1.2",
                "42455",
                " ")));
        Assert.Equal(
            "配对码应为 6 位数字",
            CommandBlockingRules.PairReason(new PairBlockingState(
                false,
                false,
                "192.168.1.2",
                "42455",
                "12345")));
        Assert.Equal(
            string.Empty,
            CommandBlockingRules.PairReason(new PairBlockingState(
                false,
                false,
                "192.168.1.2",
                "42455",
                "123456")));
        Assert.Equal(
            "连接端口应为 1–65535 之间的数字",
            CommandBlockingRules.ConnectReason(new ConnectBlockingState(
                false,
                false,
                "192.168.1.2",
                "0")));
    }
}
