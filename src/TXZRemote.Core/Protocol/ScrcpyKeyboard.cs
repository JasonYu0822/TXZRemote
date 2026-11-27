using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Protocol;

public readonly record struct WebKeyboardInput(
    string? Code = null,
    int? KeyCode = null,
    string? Key = null);

public static class ScrcpyKeyboard
{
    private static readonly IReadOnlyDictionary<string, int> WebKeyboardCodeMap =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Backspace"] = 67,
            ["Tab"] = 61,
            ["Enter"] = 66,
            ["NumpadEnter"] = 66,
            ["Escape"] = 4,
            ["Delete"] = 112,
            ["ArrowUp"] = 19,
            ["ArrowDown"] = 20,
            ["ArrowLeft"] = 21,
            ["ArrowRight"] = 22,
            ["Home"] = 122,
            ["End"] = 123,
            ["PageUp"] = 92,
            ["PageDown"] = 93,
            ["Insert"] = 124,
            ["ContextMenu"] = 82,
            ["BrowserSearch"] = 84,
            ["Search"] = 84,
            ["AudioVolumeUp"] = 24,
            ["AudioVolumeDown"] = 25,
            ["MediaPlayPause"] = 85,
            ["MediaTrackPrevious"] = 88,
            ["MediaTrackNext"] = 87,
            ["MediaStop"] = 86,
            ["Power"] = 26,
            ["F1"] = 131,
            ["F2"] = 132,
            ["F3"] = 133,
            ["F4"] = 134,
            ["F5"] = 135,
            ["F6"] = 136,
            ["F7"] = 137,
            ["F8"] = 138,
            ["F9"] = 139,
            ["F10"] = 140,
            ["F11"] = 141,
            ["F12"] = 142
        };

    private static readonly IReadOnlyDictionary<int, int> WindowsKeycodeMap =
        new Dictionary<int, int>
        {
            [8] = 67,
            [9] = 61,
            [13] = 66,
            [27] = 4,
            [46] = 112,
            [33] = 92,
            [34] = 93,
            [35] = 123,
            [36] = 122,
            [45] = 124,
            [37] = 21,
            [38] = 19,
            [39] = 22,
            [40] = 20,
            [93] = 82,
            [112] = 131,
            [113] = 132,
            [114] = 133,
            [115] = 134,
            [116] = 135,
            [117] = 136,
            [118] = 137,
            [119] = 138,
            [120] = 139,
            [121] = 140,
            [122] = 141,
            [123] = 142,
            [174] = 25,
            [175] = 24,
            [176] = 87,
            [177] = 88,
            [178] = 86,
            [179] = 85,
            [170] = 84
        };

    private static readonly IReadOnlyDictionary<string, RemoteKeyId> RemoteCodeMap =
        new Dictionary<string, RemoteKeyId>(StringComparer.Ordinal)
        {
            ["Escape"] = RemoteKeyId.Back,
            ["Home"] = RemoteKeyId.Home,
            ["Power"] = RemoteKeyId.Power,
            ["AudioVolumeUp"] = RemoteKeyId.VolumeUp,
            ["AudioVolumeDown"] = RemoteKeyId.VolumeDown,
            ["ContextMenu"] = RemoteKeyId.Menu,
            ["BrowserSearch"] = RemoteKeyId.Search,
            ["Search"] = RemoteKeyId.Search,
            ["ArrowUp"] = RemoteKeyId.DpadUp,
            ["ArrowDown"] = RemoteKeyId.DpadDown,
            ["ArrowLeft"] = RemoteKeyId.DpadLeft,
            ["ArrowRight"] = RemoteKeyId.DpadRight,
            ["Enter"] = RemoteKeyId.DpadCenter,
            ["NumpadEnter"] = RemoteKeyId.DpadCenter,
            ["MediaTrackPrevious"] = RemoteKeyId.MediaPrevious,
            ["MediaPlayPause"] = RemoteKeyId.MediaPlayPause,
            ["MediaTrackNext"] = RemoteKeyId.MediaNext,
            ["MediaStop"] = RemoteKeyId.MediaStop
        };

    private static readonly IReadOnlyDictionary<int, RemoteKeyId> RemoteKeycodeMap =
        new Dictionary<int, RemoteKeyId>
        {
            [27] = RemoteKeyId.Back,
            [36] = RemoteKeyId.Home,
            [38] = RemoteKeyId.DpadUp,
            [40] = RemoteKeyId.DpadDown,
            [37] = RemoteKeyId.DpadLeft,
            [39] = RemoteKeyId.DpadRight,
            [13] = RemoteKeyId.DpadCenter,
            [93] = RemoteKeyId.Menu,
            [170] = RemoteKeyId.Search,
            [174] = RemoteKeyId.VolumeDown,
            [175] = RemoteKeyId.VolumeUp,
            [176] = RemoteKeyId.MediaNext,
            [177] = RemoteKeyId.MediaPrevious,
            [178] = RemoteKeyId.MediaStop,
            [179] = RemoteKeyId.MediaPlayPause
        };

    public static int? WebKeyboardToAndroidKeycode(WebKeyboardInput input)
    {
        if (!string.IsNullOrEmpty(input.Code) &&
            WebKeyboardCodeMap.TryGetValue(input.Code, out var mappedCode))
        {
            return mappedCode;
        }

        if (input.KeyCode is int keyCode &&
            WindowsKeycodeMap.TryGetValue(keyCode, out var mappedKeyCode))
        {
            return mappedKeyCode;
        }

        return null;
    }

    public static RemoteKeyId? WebKeyboardToRemoteKey(WebKeyboardInput input)
    {
        if (!string.IsNullOrEmpty(input.Code) &&
            RemoteCodeMap.TryGetValue(input.Code, out var mappedCode))
        {
            return mappedCode;
        }

        if (input.KeyCode is int keyCode &&
            RemoteKeycodeMap.TryGetValue(keyCode, out var mappedKeyCode))
        {
            return mappedKeyCode;
        }

        return null;
    }
}
