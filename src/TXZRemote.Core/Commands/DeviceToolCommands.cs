using System.Globalization;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public enum RemoteKeyGroup
{
    System,
    Dpad,
    Media
}

public sealed record QuickActionDefinition(
    QuickActionId Id,
    string Title,
    bool Destructive,
    string? Confirmation);

public sealed record RemoteKeyDefinition(
    RemoteKeyId Id,
    string Title,
    RemoteKeyGroup Group,
    int KeyCode);

public static class DeviceToolCommands
{
    public static IReadOnlyList<QuickActionDefinition> QuickActions { get; } =
        Array.AsReadOnly(new[]
        {
            new QuickActionDefinition(
                QuickActionId.EnterReverse,
                "开始倒车",
                false,
                "会向 TXZ 应用广播进入倒车事件。"),
            new QuickActionDefinition(
                QuickActionId.QuitReverse,
                "结束倒车",
                false,
                "会向 TXZ 应用广播退出倒车事件。"),
            new QuickActionDefinition(
                QuickActionId.OpenDebugPage,
                "进入调试页",
                false,
                null),
            new QuickActionDefinition(
                QuickActionId.EnableTxzLog,
                "启用语音日志",
                false,
                null),
            new QuickActionDefinition(
                QuickActionId.EnableSaveVoice,
                "启用录音保存",
                false,
                null),
            new QuickActionDefinition(
                QuickActionId.EnableYzsLog,
                "启用云知声日志",
                false,
                null),
            new QuickActionDefinition(
                QuickActionId.ClearVoice,
                "删除设备录音",
                true,
                "将删除设备上的 /sdcard/txz/voice 目录，且无法恢复。")
        });

    public static IReadOnlyList<RemoteKeyDefinition> RemoteKeys { get; } =
        Array.AsReadOnly(new[]
        {
            new RemoteKeyDefinition(RemoteKeyId.Back, "返回", RemoteKeyGroup.System, 4),
            new RemoteKeyDefinition(RemoteKeyId.Home, "主屏幕", RemoteKeyGroup.System, 3),
            new RemoteKeyDefinition(RemoteKeyId.Power, "电源", RemoteKeyGroup.System, 26),
            new RemoteKeyDefinition(RemoteKeyId.VolumeUp, "增大音量", RemoteKeyGroup.System, 24),
            new RemoteKeyDefinition(RemoteKeyId.VolumeDown, "减小音量", RemoteKeyGroup.System, 25),
            new RemoteKeyDefinition(RemoteKeyId.Menu, "菜单", RemoteKeyGroup.System, 82),
            new RemoteKeyDefinition(RemoteKeyId.Search, "搜索", RemoteKeyGroup.System, 84),
            new RemoteKeyDefinition(RemoteKeyId.DpadUp, "上", RemoteKeyGroup.Dpad, 19),
            new RemoteKeyDefinition(RemoteKeyId.DpadDown, "下", RemoteKeyGroup.Dpad, 20),
            new RemoteKeyDefinition(RemoteKeyId.DpadLeft, "左", RemoteKeyGroup.Dpad, 21),
            new RemoteKeyDefinition(RemoteKeyId.DpadRight, "右", RemoteKeyGroup.Dpad, 22),
            new RemoteKeyDefinition(RemoteKeyId.DpadCenter, "确认", RemoteKeyGroup.Dpad, 23),
            new RemoteKeyDefinition(RemoteKeyId.MediaPrevious, "上一首", RemoteKeyGroup.Media, 88),
            new RemoteKeyDefinition(RemoteKeyId.MediaPlayPause, "播放 / 暂停", RemoteKeyGroup.Media, 85),
            new RemoteKeyDefinition(RemoteKeyId.MediaNext, "下一首", RemoteKeyGroup.Media, 87),
            new RemoteKeyDefinition(RemoteKeyId.MediaStop, "停止", RemoteKeyGroup.Media, 86)
        });

    public static string[] QuickActionArgs(
        QuickActionId action,
        string? targetSerial)
    {
        var serial = targetSerial is null
            ? string.Empty
            : JsText.Trim(targetSerial);
        if (string.IsNullOrEmpty(serial))
        {
            return Array.Empty<string>();
        }

        string[] command;
        switch (action)
        {
            case QuickActionId.EnterReverse:
                command = new[]
                {
                    "am",
                    "broadcast",
                    "-a",
                    "com.txznet.txz.invoke",
                    "-d",
                    "txznet://com.txznet.txz/comm.power.ENTER_REVERSE"
                };
                break;
            case QuickActionId.QuitReverse:
                command = new[]
                {
                    "am",
                    "broadcast",
                    "-a",
                    "com.txznet.txz.invoke",
                    "-d",
                    "txznet://com.txznet.txz/comm.power.QUIT_REVERSE"
                };
                break;
            case QuickActionId.OpenDebugPage:
                command = new[]
                {
                    "am",
                    "start",
                    "-n",
                    "com.txznet.txz/.module.ui.TestActivity"
                };
                break;
            case QuickActionId.EnableTxzLog:
                command = new[] { "touch", "/sdcard/txz/log_enable_file" };
                break;
            case QuickActionId.EnableSaveVoice:
                command = new[] { "touch", "/sdcard/txz/save_voice.debug" };
                break;
            case QuickActionId.EnableYzsLog:
                command = new[] { "touch", "/sdcard/txz/yzs_log.debug" };
                break;
            case QuickActionId.ClearVoice:
                command = new[] { "rm", "-rf", "/sdcard/txz/voice" };
                break;
            default:
                return Array.Empty<string>();
        }

        return new[] { "-s", serial, "shell" }.Concat(command).ToArray();
    }

    public static string[] RemoteKeyArgs(
        RemoteKeyId key,
        string? targetSerial)
    {
        var serial = targetSerial is null
            ? string.Empty
            : JsText.Trim(targetSerial);
        if (string.IsNullOrEmpty(serial))
        {
            return Array.Empty<string>();
        }

        var definition = RemoteKeys.FirstOrDefault(item => item.Id == key);
        return definition is null
            ? Array.Empty<string>()
            : new[]
            {
                "-s",
                serial,
                "shell",
                "input",
                "keyevent",
                definition.KeyCode.ToString(CultureInfo.InvariantCulture)
            };
    }

    public static bool TryParseCallEvent(string value, out CallEventKind kind)
    {
        switch (value)
        {
            case "incoming":
            case "txz.call.notifyIncoming":
                kind = CallEventKind.Incoming;
                return true;
            case "makeCall":
            case "txz.call.notifyMakeCall":
                kind = CallEventKind.MakeCall;
                return true;
            case "offhook":
            case "txz.call.notifyOffhook":
                kind = CallEventKind.Offhook;
                return true;
            case "idle":
            case "txz.call.notifyIdle":
                kind = CallEventKind.Idle;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static string[] CallEventArgs(
        string callEvent,
        string name,
        string number,
        string? targetSerial)
    {
        return TryParseCallEvent(callEvent, out var kind)
            ? CallEventArgs(kind, name, number, targetSerial)
            : Array.Empty<string>();
    }

    public static string[] CallEventArgs(
        CallEventKind callEvent,
        string name,
        string number,
        string? targetSerial)
    {
        var serial = targetSerial is null
            ? string.Empty
            : JsText.Trim(targetSerial);
        if (string.IsNullOrEmpty(serial))
        {
            return Array.Empty<string>();
        }

        var normalizedNumber = JsText.Trim(number);
        if ((callEvent == CallEventKind.Incoming ||
                callEvent == CallEventKind.MakeCall) &&
            normalizedNumber.Length == 0)
        {
            return Array.Empty<string>();
        }

        string parameters;
        string eventName;
        switch (callEvent)
        {
            case CallEventKind.Incoming:
                parameters =
                    $"{{\"asr\":true,\"name\":{JsonString(JsText.Trim(name))}," +
                    $"\"num\":{JsonString(normalizedNumber)},\"tts\":true}}";
                eventName = "txz.call.notifyIncoming";
                break;
            case CallEventKind.MakeCall:
                parameters = $"{{\"num\":{JsonString(normalizedNumber)}}}";
                eventName = "txz.call.notifyMakeCall";
                break;
            case CallEventKind.Offhook:
                parameters = string.Empty;
                eventName = "txz.call.notifyOffhook";
                break;
            case CallEventKind.Idle:
                parameters = string.Empty;
                eventName = "txz.call.notifyIdle";
                break;
            default:
                return Array.Empty<string>();
        }

        var suffix = parameters.Length > 0
            ? $"?{AdbCommandBuilder.PercentEncode(parameters)}"
            : string.Empty;
        return new[]
        {
            "-s",
            serial,
            "shell",
            "am",
            "broadcast",
            "-a",
            "com.txznet.txz.invoke",
            "-d",
            $"txznet://com.txznet.txz/{eventName}{suffix}"
        };
    }

    private static string JsonString(string value)
    {
        var result = "\"";
        foreach (var character in value)
        {
            switch (character)
            {
                case '"':
                    result += "\\\"";
                    break;
                case '\\':
                    result += "\\\\";
                    break;
                case '\b':
                    result += "\\b";
                    break;
                case '\f':
                    result += "\\f";
                    break;
                case '\n':
                    result += "\\n";
                    break;
                case '\r':
                    result += "\\r";
                    break;
                case '\t':
                    result += "\\t";
                    break;
                default:
                    if (character <= '\u001f')
                    {
                        result += "\\u" +
                            ((int)character).ToString(
                                "x4",
                                CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        result += character;
                    }

                    break;
            }
        }

        return result + "\"";
    }
}
