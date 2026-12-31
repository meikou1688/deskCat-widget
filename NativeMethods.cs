using System.Runtime.InteropServices;

namespace DeskWidget;

internal static class NativeMethods
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x80;
    public const int WS_EX_TRANSPARENT = 0x20;
    public const int WS_EX_LAYERED = 0x80000;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_SYSCOMMAND = 0x0112;
    public const int SC_SIZE = 0xF000;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>
    /// 有其他程式佔滿整個螢幕（全螢幕遊戲、影片、簡報模式）時回傳 true，這時不該跳通知打擾。
    /// 用的是 Windows 自己判斷「現在適不適合跳通知」的結果：2 全螢幕程式、3 Direct3D 全螢幕、4 簡報模式。
    /// </summary>
    public static bool FullScreenBusy()
    {
        try { return SHQueryUserNotificationState(out int st) == 0 && (st is 2 or 3 or 4); }
        catch { return false; }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [StructLayout(LayoutKind.Sequential)] private struct PointL { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RectL { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectL rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(PointL pt, uint flags);

    /// <summary>視窗上緣（拖曳用的標題區）是不是落在任何一個螢幕上。拿不到資訊時當作在。</summary>
    public static bool HeaderOnAnyMonitor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return true;
        int y = r.Top + Math.Min(40, Math.Max(1, (r.Bottom - r.Top) / 2));
        // 左、中、右三點至少要有兩點看得到，才抓得到、拖得動
        int seen = 0;
        foreach (int x in new[] { r.Left + 30, (r.Left + r.Right) / 2, r.Right - 30 })
            if (MonitorFromPoint(new PointL { X = x, Y = y }, 0 /* MONITOR_DEFAULTTONULL */) != IntPtr.Zero) seen++;
        return seen >= 2;
    }
}
