using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace TXZRemote.App.Media;

internal static class MirrorKeyboard
{
    public static bool IsControlDown() => IsDown(VirtualKey.Control);

    public static bool IsAltDown() => IsDown(VirtualKey.Menu);

    public static bool IsWindowsDown() =>
        IsDown(VirtualKey.LeftWindows) ||
        IsDown(VirtualKey.RightWindows);

    public static bool TryMapKey(
        VirtualKey key,
        out int keycode)
    {
        keycode = key switch
        {
            VirtualKey.Tab => 61,
            VirtualKey.Enter => 66,
            VirtualKey.Back => 67,
            VirtualKey.Delete => 112,
            VirtualKey.Up => 19,
            VirtualKey.Down => 20,
            VirtualKey.Left => 21,
            VirtualKey.Right => 22,
            VirtualKey.Home => 122,
            VirtualKey.End => 123,
            VirtualKey.PageUp => 92,
            VirtualKey.PageDown => 93,
            VirtualKey.Insert => 124,
            VirtualKey.F1 => 131,
            VirtualKey.F2 => 132,
            VirtualKey.F3 => 133,
            VirtualKey.F4 => 134,
            VirtualKey.F5 => 135,
            VirtualKey.F6 => 136,
            VirtualKey.F7 => 137,
            VirtualKey.F8 => 138,
            VirtualKey.F9 => 139,
            VirtualKey.F10 => 140,
            VirtualKey.F11 => 141,
            VirtualKey.F12 => 142,
            _ => 0
        };
        return keycode > 0;
    }

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) &
            CoreVirtualKeyStates.Down) != 0;
}
