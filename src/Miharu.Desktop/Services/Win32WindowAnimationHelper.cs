using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Styling;

namespace Miharu.Desktop.Services;

/// <summary>
/// Preserves native Windows 11 rounded corners, edge resizing, and smooth DWM minimize, maximize,
/// and restore animations on borderless <c>ExtendClientAreaToDecorationsHint</c> windows while
/// eliminating the 8px Win32 non-client frame on the left, right, and bottom edges via
/// <c>WM_NCCALCSIZE</c>.
/// </summary>
internal static class Win32WindowAnimationHelper
{
    private const int GwlStyle = -16;
    private const uint WsCaption = 0x00C0_0000;
    private const uint WsSysMenu = 0x0008_0000;
    private const uint WsThickFrame = 0x0004_0000;
    private const uint WsMinimizeBox = 0x0002_0000;
    private const uint WsMaximizeBox = 0x0001_0000;
    private const uint RequiredAnimationStyles = WsCaption | WsSysMenu | WsThickFrame | WsMinimizeBox | WsMaximizeBox;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;

    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaCloak = 13;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;
    private const uint DwmwaColorNone = 0xFFFF_FFFE;

    private const uint WmShowWindow = 0x0018;
    private const uint WmWindowPosChanging = 0x0046;
    private const uint WmNcCalcSize = 0x0083;
    private const uint WmNcHitTest = 0x0084;
    private const uint WmSysCommand = 0x0112;
    private const nint ScMinimize = 0xF020;
    private const nint ScMaximize = 0xF030;
    private const nint ScRestore = 0xF120;

    private const int SmCxSizeFrame = 32;
    private const int SmCySizeFrame = 33;
    private const int SmCxPaddedBorder = 92;

    private const nint HtLeft = 10;
    private const nint HtRight = 11;
    private const nint HtTop = 12;
    private const nint HtTopLeft = 13;
    private const nint HtTopRight = 14;
    private const nint HtBottom = 15;
    private const nint HtBottomLeft = 16;
    private const nint HtBottomRight = 17;

    private const int ResizeBorderDip = 6;

    private static readonly ConditionalWeakTable<Window, HookState> Hooks = [];

    /// <summary>
    /// Registers Avalonia's Win32 style and WndProc hooks so <c>WS_CAPTION | WS_SYSMENU</c> are preserved
    /// for native DWM animations and rounded corners while <c>WM_NCCALCSIZE</c> eliminates the 8px
    /// non-client frame around the left, right, and bottom edges.
    /// </summary>
    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (Hooks.TryGetValue(window, out _))
        {
            return;
        }

        Win32Properties.CustomWindowStylesCallback styleCallback = (style, exStyle) =>
        {
            if (window.WindowState == WindowState.FullScreen)
            {
                return (style, exStyle);
            }

            return (style | RequiredAnimationStyles, exStyle);
        };

        Win32Properties.CustomWndProcHookCallback wndProcCallback = (nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled) =>
            HandleWndProc(window, hWnd, msg, wParam, lParam, ref handled);

        Hooks.Add(window, new HookState(styleCallback, wndProcCallback));
        Win32Properties.AddWindowStylesCallback(window, styleCallback);
        Win32Properties.AddWndProcHookCallback(window, wndProcCallback);
    }

    /// <summary>
    /// Cloaks the window via <c>DWMWA_CLOAK</c> before it is shown so DWM still composes
    /// Avalonia's first frames off-screen without flashing an empty transparent outline.
    /// </summary>
    public static void CloakForStartup(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (Hooks.TryGetValue(window, out HookState? state))
        {
            state.IsStartupCloaked = true;
        }

        nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd != nint.Zero)
        {
            SetCloakedCore(hwnd, cloaked: true);
        }
    }

    /// <summary>
    /// Uncloaks the window once Avalonia has rendered its initial frame(s).
    /// </summary>
    public static void UncloakAfterFirstFrame(Window window, string triggerSource)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (Hooks.TryGetValue(window, out HookState? state))
        {
            state.IsStartupCloaked = false;
        }

        nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd != nint.Zero)
        {
            try
            {
                // Ensure DWM has sampled the committed ANGLE/WinUIComposition surface before revealing the HWND.
                _ = DwmFlush();
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("Win32WindowAnimationHelper.DwmFlush", ex);
            }

            SetCloakedCore(hwnd, cloaked: false);
            CrashLogger.LogMessage(
                "INFO",
                "Win32WindowAnimationHelper.UncloakAfterFirstFrame",
                $"Window uncloaked via {triggerSource}");
        }
    }

    public static void Detach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (Hooks.TryGetValue(window, out HookState? state))
        {
            Win32Properties.RemoveWindowStylesCallback(window, state.StyleCallback);
            Win32Properties.RemoveWndProcHookCallback(window, state.WndProcCallback);
            Hooks.Remove(window);
        }
    }

    public static void EnableNativeAnimations(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd == nint.Zero)
        {
            return;
        }

        try
        {
            nint currentStyle = GetWindowLongPtr(hwnd, GwlStyle);
            nint desiredStyle = window.WindowState == WindowState.FullScreen
                ? currentStyle
                : currentStyle | (nint)RequiredAnimationStyles;

            if (desiredStyle != currentStyle)
            {
                _ = SetWindowLongPtr(hwnd, GwlStyle, desiredStyle);
            }

            // Trigger WM_NCCALCSIZE so the 8px non-client border is removed immediately on open.
            _ = SetWindowPos(
                hwnd,
                nint.Zero,
                0,
                0,
                0,
                0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

            RefreshDwmAttributes(window);

            CrashLogger.LogMessage(
                "INFO",
                "Win32WindowAnimationHelper.EnableNativeAnimations",
                $"Style before=0x{currentStyle:X}, after=0x{desiredStyle:X}");
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("Win32WindowAnimationHelper.EnableNativeAnimations", ex);
        }
    }

    /// <summary>
    /// Applies Windows 11 rounded corners (<c>DWMWCP_ROUND</c> in normal state; flush edges in fullscreen),
    /// suppresses the visible 1px DWM outer window border (<c>DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE</c>),
    /// syncs immersive dark mode, and ensures DWM transition animations remain enabled.
    /// </summary>
    public static void RefreshDwmAttributes(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd == nint.Zero)
        {
            return;
        }

        try
        {
            int transitionsDisabled = 0;
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaTransitionsForceDisabled,
                ref transitionsDisabled,
                sizeof(int));

            int useDarkMode = window.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaUseImmersiveDarkMode,
                ref useDarkMode,
                sizeof(int));

            int cornerPreference = window.WindowState == WindowState.FullScreen
                ? DwmwcpDoNotRound
                : DwmwcpRound;
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaWindowCornerPreference,
                ref cornerPreference,
                sizeof(int));

            int borderColor = unchecked((int)DwmwaColorNone);
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaBorderColor,
                ref borderColor,
                sizeof(int));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("Win32WindowAnimationHelper.RefreshDwmAttributes", ex);
        }
    }

    public static void Minimize(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!TryPostSysCommand(window, ScMinimize))
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    public static void ToggleMaximizeRestore(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        bool isMaximized = window.WindowState == WindowState.Maximized;
        nint command = isMaximized ? ScRestore : ScMaximize;
        if (!TryPostSysCommand(window, command))
        {
            window.WindowState = isMaximized ? WindowState.Normal : WindowState.Maximized;
        }
    }

    /// <summary>
    /// Restores the window if minimized and brings it to the foreground.
    /// </summary>
    public static void BringToForeground(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (OperatingSystem.IsWindows())
        {
            nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (hwnd != nint.Zero)
            {
                if (IsIconic(hwnd))
                {
                    _ = ShowWindow(hwnd, SwRestore);
                }
                else if (window.WindowState == WindowState.Minimized)
                {
                    window.WindowState = WindowState.Normal;
                }

                _ = SetForegroundWindow(hwnd);
            }
        }
        else if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private static nint HandleWndProc(
        Window window,
        nint hWnd,
        uint msg,
        nint wParam,
        nint lParam,
        ref bool handled)
    {
        if (Hooks.TryGetValue(window, out HookState? hookState) && hookState.IsStartupCloaked)
        {
            if (msg == WmShowWindow && wParam != nint.Zero)
            {
                SetCloakedCore(hWnd, cloaked: true);
            }
            else if (msg == WmWindowPosChanging && lParam != nint.Zero)
            {
                WindowPos pos = Marshal.PtrToStructure<WindowPos>(lParam);
                if ((pos.Flags & SwpShowWindow) != 0)
                {
                    SetCloakedCore(hWnd, cloaked: true);
                }
            }
        }

        if (msg == WmNcCalcSize && wParam != nint.Zero && window.WindowState != WindowState.FullScreen)
        {
            if (IsZoomed(hWnd))
            {
                uint dpi = GetDpiForWindow(hWnd);
                if (dpi == 0)
                {
                    dpi = 96;
                }

                int paddedBorder = GetSystemMetricsForDpi(SmCxPaddedBorder, dpi);
                int frameX = GetSystemMetricsForDpi(SmCxSizeFrame, dpi) + paddedBorder;
                int frameY = GetSystemMetricsForDpi(SmCySizeFrame, dpi) + paddedBorder;

                NativeRect rect = Marshal.PtrToStructure<NativeRect>(lParam);
                rect.Left += frameX;
                rect.Top += frameY;
                rect.Right -= frameX;
                rect.Bottom -= frameY;
                Marshal.StructureToPtr(rect, lParam, fDeleteOld: false);
            }

            handled = true;
            return nint.Zero;
        }

        if (msg == WmNcHitTest && window.WindowState == WindowState.Normal && !IsZoomed(hWnd))
        {
            if (GetWindowRect(hWnd, out NativeRect windowRect))
            {
                int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
                int y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));

                uint dpi = GetDpiForWindow(hWnd);
                int border = Math.Max(4, (int)Math.Round(ResizeBorderDip * (dpi > 0 ? dpi / 96.0 : 1.0)));

                bool onLeft = x >= windowRect.Left && x < windowRect.Left + border;
                bool onRight = x <= windowRect.Right && x > windowRect.Right - border;
                bool onTop = y >= windowRect.Top && y < windowRect.Top + border;
                bool onBottom = y <= windowRect.Bottom && y > windowRect.Bottom - border;

                if (onTop && onLeft)
                {
                    handled = true;
                    return HtTopLeft;
                }

                if (onTop && onRight)
                {
                    handled = true;
                    return HtTopRight;
                }

                if (onBottom && onLeft)
                {
                    handled = true;
                    return HtBottomLeft;
                }

                if (onBottom && onRight)
                {
                    handled = true;
                    return HtBottomRight;
                }

                if (onLeft)
                {
                    handled = true;
                    return HtLeft;
                }

                if (onRight)
                {
                    handled = true;
                    return HtRight;
                }

                if (onTop)
                {
                    handled = true;
                    return HtTop;
                }

                if (onBottom)
                {
                    handled = true;
                    return HtBottom;
                }
            }
        }

        return nint.Zero;
    }

    private static bool TryPostSysCommand(Window window, nint sysCommand)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        nint hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd == nint.Zero)
        {
            return false;
        }

        if (window.WindowState != WindowState.FullScreen)
        {
            nint currentStyle = GetWindowLongPtr(hwnd, GwlStyle);
            nint desiredStyle = currentStyle | (nint)RequiredAnimationStyles;
            if (desiredStyle != currentStyle)
            {
                _ = SetWindowLongPtr(hwnd, GwlStyle, desiredStyle);
            }
        }

        return PostMessage(hwnd, WmSysCommand, sysCommand, nint.Zero);
    }

    private static void SetCloakedCore(nint hwnd, bool cloaked)
    {
        try
        {
            int cloakValue = cloaked ? 1 : 0;
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaCloak,
                ref cloakValue,
                sizeof(int));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("Win32WindowAnimationHelper.SetCloakedCore", ex, $"Cloaked={cloaked}");
        }
    }

    private sealed class HookState(
        Win32Properties.CustomWindowStylesCallback styleCallback,
        Win32Properties.CustomWndProcHookCallback wndProcCallback)
    {
        public Win32Properties.CustomWindowStylesCallback StyleCallback { get; } = styleCallback;
        public Win32Properties.CustomWndProcHookCallback WndProcCallback { get; } = wndProcCallback;
        public bool IsStartupCloaked { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Hwnd;
        public nint HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDpiForWindow(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmFlush();
}
