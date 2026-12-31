using System.Runtime.InteropServices;

namespace SysPulseMonitor.Native;

internal static class Win32Api
{
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_ROUND = 2;

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    public const int DWMSBT_NONE = 1;
    public const int DWMSBT_MAINWINDOW = 2;       // Windows 11 Mica
    public const int DWMSBT_TRANSIENTWINDOW = 3;  // Windows 11 Acrylic
    public const int DWMSBT_TABBEDWINDOW = 4;     // Windows 11 Mica Alt
    public const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    public static void ApplyTitleBarTheme(IntPtr handle, bool dark, bool rounded = true)
    {
        if (handle == IntPtr.Zero) return;
        try
        {
            int useDark = dark ? 1 : 0;
            int hr = DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            if (hr != 0)
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
            if (rounded)
            {
                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            }
        }
        catch { }
    }

    /// <summary>
    /// Applies Windows 11 DWM Mica / Acrylic backdrop + luminous Liquid Glass border rim safely
    /// (gracefully degrades to crisp rounded corners on Windows 10 without error).
    /// </summary>
    public static void ApplyWindowBackdrop(IntPtr handle, bool dark, bool liquidGlass, bool transientOverlay = false)
    {
        if (handle == IntPtr.Zero) return;
        ApplyTitleBarTheme(handle, dark, rounded: true);
        try
        {
            if (Environment.OSVersion.Version.Build >= 22621)
            {
                int backdrop = liquidGlass
                    ? (transientOverlay ? DWMSBT_TRANSIENTWINDOW : DWMSBT_TABBEDWINDOW)
                    : DWMSBT_NONE;
                DwmSetWindowAttribute(handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));

                // COLORREF is 0x00BBGGRR: luminous ice-cyan rim in Liquid Glass, default otherwise
                int borderColor = liquidGlass
                    ? (dark ? 0x00F8BD38 : 0x00FCDB96)
                    : DWMWA_COLOR_DEFAULT;
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
            }
        }
        catch { }
    }

    private const int WM_SETREDRAW = 0x000B;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_FRAME = 0x0400;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    /// <summary>
    /// Suspends Win32 repainting on a window tree so bulk theme/color updates complete in one atomic frame.
    /// </summary>
    public static void BeginRedrawFreeze(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        try { SendMessage(handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    /// <summary>
    /// Resumes Win32 repainting and triggers a single atomic composite repaint of the entire window tree.
    /// </summary>
    public static void EndRedrawFreeze(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        try
        {
            SendMessage(handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            RedrawWindow(handle, IntPtr.Zero, IntPtr.Zero, RDW_ERASE | RDW_FRAME | RDW_INVALIDATE | RDW_ALLCHILDREN);
        }
        catch { }
    }

    public static void SetClickThrough(IntPtr handle, bool enable)
    {
        if (handle == IntPtr.Zero) return;
        int exStyle = GetWindowLong(handle, GWL_EXSTYLE);
        if (enable)
            exStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
        else
            exStyle &= ~WS_EX_TRANSPARENT;
        SetWindowLong(handle, GWL_EXSTYLE, exStyle);
    }

    public static bool IsForegroundFullscreen(Screen? targetScreen = null)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == GetDesktopWindow() || fg == GetShellWindow()) return false;

        var cls = new System.Text.StringBuilder(64);
        if (GetClassName(fg, cls, cls.Capacity) > 0)
        {
            string className = cls.ToString();
            if (className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")
                return false;
        }

        if (!GetWindowRect(fg, out RECT r)) return false;
        var fgScreen = Screen.FromHandle(fg);
        if (targetScreen != null && !string.Equals(fgScreen.DeviceName, targetScreen.DeviceName, StringComparison.OrdinalIgnoreCase))
            return false;

        var b = fgScreen.Bounds;
        return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
    }

    public static Screen GetTargetScreen(int monitorIndex)
    {
        var screens = Screen.AllScreens;
        if (screens.Length == 0) return Screen.PrimaryScreen!;
        if (monitorIndex <= 0 || monitorIndex > screens.Length)
            return Screen.PrimaryScreen ?? screens[0];
        return screens[monitorIndex - 1];
    }

    /// <summary>
    /// Finds the taskbar rectangle on the selected monitor (primary Shell_TrayWnd or secondary Shell_SecondaryTrayWnd).
    /// </summary>
    public static bool TryGetTaskbarRects(int monitorIndex, out RECT taskbarRect, out RECT trayNotifyRect, out Screen resolvedScreen)
    {
        taskbarRect = default;
        trayNotifyRect = default;
        resolvedScreen = GetTargetScreen(monitorIndex);

        if (resolvedScreen.Primary)
        {
            IntPtr trayWnd = FindWindow("Shell_TrayWnd", null);
            if (trayWnd == IntPtr.Zero || !GetWindowRect(trayWnd, out taskbarRect))
                return false;

            IntPtr notifyWnd = FindWindowEx(trayWnd, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notifyWnd != IntPtr.Zero)
                GetWindowRect(notifyWnd, out trayNotifyRect);
            return true;
        }

        // Secondary monitor taskbar lookup (Windows 10/11 Shell_SecondaryTrayWnd)
        RECT found = default;
        bool hasFound = false;
        var targetBounds = resolvedScreen.Bounds;
        var sb = new System.Text.StringBuilder(64);

        EnumWindows((hwnd, _) =>
        {
            sb.Clear();
            GetClassName(hwnd, sb, sb.Capacity);
            if (sb.ToString() == "Shell_SecondaryTrayWnd" && GetWindowRect(hwnd, out RECT r))
            {
                if (targetBounds.IntersectsWith(r.ToRectangle()))
                {
                    found = r;
                    hasFound = true;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        if (hasFound)
        {
            taskbarRect = found;
            // Secondary taskbars have no TrayNotifyWnd; leave right margin for Win 11 clock
            trayNotifyRect = new RECT { Left = found.Right - 96, Top = found.Top, Right = found.Right, Bottom = found.Bottom };
            return true;
        }

        // Fallback to primary taskbar if secondary taskbar is disabled
        return TryGetTaskbarRects(0, out taskbarRect, out trayNotifyRect, out resolvedScreen);
    }

    // Per-pixel alpha layered window support (crisp anti-aliased glowing J.A.R.V.I.S. Arc-Reactor orb)
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;
    private const int ULW_ALPHA = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT_API
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE_API
    {
        public int CX;
        public int CY;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref POINT_API pptDst,
        ref SIZE_API psize,
        IntPtr hdcSrc,
        ref POINT_API pptSrc,
        uint crKey,
        ref BLENDFUNCTION pblend,
        int dwFlags);

    public static void SetLayeredBitmap(IntPtr hwnd, Bitmap bitmap, Point screenLocation, byte opacity = 255)
    {
        if (hwnd == IntPtr.Zero || bitmap.Width <= 0 || bitmap.Height <= 0) return;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return;
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memDc, hBitmap);

            var size = new SIZE_API { CX = bitmap.Width, CY = bitmap.Height };
            var srcPt = new POINT_API { X = 0, Y = 0 };
            var dstPt = new POINT_API { X = screenLocation.X, Y = screenLocation.Y };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = opacity,
                AlphaFormat = AC_SRC_ALPHA
            };

            UpdateLayeredWindow(hwnd, screenDc, ref dstPt, ref size, memDc, ref srcPt, 0, ref blend, ULW_ALPHA);
        }
        catch { }
        finally
        {
            if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
