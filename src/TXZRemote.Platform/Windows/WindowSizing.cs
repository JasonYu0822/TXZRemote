using System.Runtime.InteropServices;

namespace TXZRemote.Platform.Windows;

public static class WindowSizing
{
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmNcDestroy = 0x0082;
    private static readonly UIntPtr SubclassId = new(0x54585A);
    private static readonly Dictionary<IntPtr, SubclassProc> Procedures = [];
    private static readonly object Sync = new();

    public static void EnforceMinimumSize(IntPtr windowHandle, int minimumWidthDips, int minimumHeightDips)
    {
        if (windowHandle == IntPtr.Zero)
        {
            return;
        }

        lock (Sync)
        {
            if (Procedures.ContainsKey(windowHandle))
            {
                return;
            }

            SubclassProc procedure = (hwnd, message, wParam, lParam, _, _) =>
            {
                if (message == WmGetMinMaxInfo)
                {
                    var dpi = GetDpiForWindow(hwnd);
                    var scale = dpi == 0 ? 1d : dpi / 96d;
                    var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                    info.MinimumTrackSize.X = (int)Math.Ceiling(minimumWidthDips * scale);
                    info.MinimumTrackSize.Y = (int)Math.Ceiling(minimumHeightDips * scale);
                    Marshal.StructureToPtr(info, lParam, fDeleteOld: false);
                }
                else if (message == WmNcDestroy)
                {
                    RemoveWindowSubclass(hwnd, Procedures[hwnd], SubclassId);
                    lock (Sync)
                    {
                        Procedures.Remove(hwnd);
                    }
                    return DefSubclassProc(hwnd, message, wParam, lParam);
                }

                return DefSubclassProc(hwnd, message, wParam, lParam);
            };

            if (SetWindowSubclass(windowHandle, procedure, SubclassId, IntPtr.Zero))
            {
                Procedures[windowHandle] = procedure;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaximumSize;
        public Point MaximumPosition;
        public Point MinimumTrackSize;
        public Point MaximumTrackSize;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr SubclassProc(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam,
        UIntPtr subclassId,
        IntPtr refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(
        IntPtr hWnd,
        SubclassProc procedure,
        UIntPtr subclassId,
        IntPtr refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hWnd,
        SubclassProc procedure,
        UIntPtr subclassId);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);
}
