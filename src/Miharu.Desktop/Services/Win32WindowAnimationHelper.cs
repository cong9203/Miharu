using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Styling;

namespace Miharu.Desktop.Services;

/// <summary>
/// Preserves native Windows 11 rounded corners and smooth DWM minimize, maximize, and restore
/// animations on borderless <c>ExtendClientAreaToDecorationsHint</c> windows by hooking Avalonia's
/// Win32 window style callback, configuring DWM attributes, and dispatching <c>WM_SYSCOMMAND</c>.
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

    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;
    private const uint DwmwaColorNone = 0xFFFF_FFFE;

    private const uint WmSysCommand = 0x0112;
    private const nint ScMinimize = 0xF020;
    private const nint ScMaximize = 0xF030;
    private const nint ScRestore = 0xF120;

    private static readonly ConditionalWeakTable<Window, Win32Properties.CustomWindowStylesCallback> StyleCallbacks = [];

    /// <summary>
    /// Registers an Avalonia <see cref="Win32Properties.AddWindowStylesCallback"/> so Avalonia never strips
    /// <c>WS_CAPTION</c>, <c>WS_SYSMENU</c>, <c>WS_THICKFRAME</c>, <c>WS_MINIMIZEBOX</c>, or <c>WS_MAXIMIZEBOX</c>
    /// during window state or property updates (except in Fullscreen mode).
    /// </summary>
    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (StyleCallbacks.TryGetValue(window, out _))
        {
            return;
        }

        Win32Properties.CustomWindowStylesCallback callback = (style, exStyle) =>
        {
            if (window.WindowState == WindowState.FullScreen)
            {
                return (style, exStyle);
            }

            return (style | RequiredAnimationStyles, exStyle);
        };

        StyleCallbacks.Add(window, callback);
        Win32Properties.AddWindowStylesCallback(window, callback);
    }

    public static void Detach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (StyleCallbacks.TryGetValue(window, out Win32Properties.CustomWindowStylesCallback? callback))
        {
            Win32Properties.RemoveWindowStylesCallback(window, callback);
            StyleCallbacks.Remove(window);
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
                _ = SetWindowPos(
                    hwnd,
                    nint.Zero,
                    0,
                    0,
                    0,
                    0,
                    SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            }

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

        // Ensure animation styles are still present immediately before dispatching WM_SYSCOMMAND.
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
}
