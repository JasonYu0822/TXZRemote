using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public sealed record DeviceToolState(
    bool AdbMissing,
    bool Busy,
    string? SelectedSerial,
    string? TargetSerial);

public sealed record BroadcastBlockingState(
    bool AdbMissing,
    bool Busy,
    string? SelectedSerial,
    string? TargetSerial,
    string VoiceText,
    string BroadcastAction,
    string UriTemplate);

public sealed record MicMuteBlockingState(
    bool AdbMissing,
    bool Busy,
    string? SelectedSerial,
    string? TargetSerial,
    bool Enabling,
    bool VirtualMicActive,
    bool Active,
    MicMuteMode Mode,
    string PackageName,
    string? AppliedStableKey,
    string? CurrentStableKey);

public sealed record PairBlockingState(
    bool AdbMissing,
    bool Busy,
    string PairHost,
    string PairPort,
    string PairCode);

public sealed record ConnectBlockingState(
    bool AdbMissing,
    bool Busy,
    string ConnectHost,
    string ConnectPort);

public static class CommandBlockingRules
{
    public static string PairReason(PairBlockingState state)
    {
        if (state.AdbMissing)
        {
            return "ADB 不可用，请检查连接环境";
        }

        if (state.Busy)
        {
            return "等待当前操作完成";
        }

        if (JsText.Trim(state.PairHost).Length == 0)
        {
            return "请填写设备弹窗里的 IP 地址";
        }

        if (AdbEndpoint.MakeAddress(state.PairHost, state.PairPort) is null)
        {
            return "配对端口应为 1–65535 之间的数字";
        }

        var code = JsText.Trim(state.PairCode);
        if (code.Length == 0)
        {
            return "请填写设备弹窗里的 6 位配对码";
        }

        return System.Text.RegularExpressions.Regex.IsMatch(code, "^[0-9]{6}$")
            ? string.Empty
            : "配对码应为 6 位数字";
    }

    public static string ConnectReason(ConnectBlockingState state)
    {
        if (state.AdbMissing)
        {
            return "ADB 不可用，请检查连接环境";
        }

        if (state.Busy)
        {
            return "等待当前操作完成";
        }

        if (JsText.Trim(state.ConnectHost).Length == 0)
        {
            return "请填写「无线调试」主界面的 IP 地址";
        }

        return AdbEndpoint.MakeAddress(state.ConnectHost, state.ConnectPort) is null
            ? "连接端口应为 1–65535 之间的数字"
            : string.Empty;
    }

    public static string DeviceToolReason(DeviceToolState state)
    {
        if (state.AdbMissing)
        {
            return "ADB 不可用，请检查连接环境";
        }

        if (state.Busy)
        {
            return "等待当前操作完成";
        }

        if (state.TargetSerial is null)
        {
            return state.SelectedSerial is null
                ? "请先连接设备"
                : "设备已离线，连接后自动选择可用设备";
        }

        return string.Empty;
    }

    public static string BroadcastReason(BroadcastBlockingState state)
    {
        var toolReason = DeviceToolReason(new DeviceToolState(
            state.AdbMissing,
            state.Busy,
            state.SelectedSerial,
            state.TargetSerial));
        if (toolReason.Length > 0)
        {
            return toolReason;
        }

        if (JsText.Trim(state.VoiceText).Length == 0)
        {
            return "请输入指令内容";
        }

        if (JsText.Trim(state.BroadcastAction).Length == 0)
        {
            return "Action 不能为空";
        }

        if (JsText.Trim(state.UriTemplate).Length == 0)
        {
            return "URI 模板不能为空";
        }

        return string.Empty;
    }

    public static string MicMuteReason(MicMuteBlockingState state)
    {
        if (state.AdbMissing)
        {
            return "ADB 不可用，请检查连接环境";
        }

        if (state.Busy)
        {
            return "等待当前操作完成";
        }

        if (state.Enabling && state.VirtualMicActive)
        {
            return "虚拟麦克风运行中，请先停止虚拟麦克风再开启麦克风静音";
        }

        if (string.IsNullOrEmpty(state.TargetSerial))
        {
            return state.SelectedSerial is null
                ? "需要先在左侧选中一台在线设备"
                : "设备已离线，请重新连接或选择其他设备";
        }

        if (!state.Enabling &&
            state.Active &&
            state.AppliedStableKey is not null &&
            !MicMuteCommands.RecordMatchesDevice(
                state.AppliedStableKey,
                state.CurrentStableKey))
        {
            return $"静音记录属于另一台设备（{state.AppliedStableKey}），请先切回该设备";
        }

        if (state.Enabling && state.Mode == MicMuteMode.App)
        {
            var packageName = JsText.Trim(state.PackageName);
            if (packageName.Length == 0)
            {
                return "单应用静音需要填写应用包名";
            }

            if (JsText.ContainsWhitespace(packageName))
            {
                return "应用包名不能包含空白字符";
            }
        }

        return string.Empty;
    }
}
