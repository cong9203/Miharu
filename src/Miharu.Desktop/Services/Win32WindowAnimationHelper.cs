using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Miharu.Desktop.Services;

/// <summary>
/// Preserves native Windows DWM minimize, maximize, and restore animations on borderless
/// <c>ExtendClientAreaToDecorationsHint</c> windows by ensuring required Win32 styles,
/// enabling DWM transitions, and routing caption button actions through <c>WM_SYSCOMMAND</c>.
/// </summary>
internal static class Win32WindowAnimationHelper
{
    private const int GwlStyle = -16;
    private const nint WsCaption = 0x00C0_0000;
    private const nint WsSysMenu = 0x0008_0000;
    private const nint WsThickFrame = 0x0004_0000;
    private const nint WsMinimizeBox = 0x0002_0000;
    private const nint WsMaximizeBox = 0x0001_0000;
    private const nint RequiredAnimationStyles = WsCaption | WsSysMenu | WsThickFrame | WsMinimizeBox | WsMaximizeBox;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private const int DwmwaTransitionsForceDisabled = 3;
    private const uint WmSysCommand = 0x0112;
    private const nint ScMinimize = 0xF020;
    private const nint ScMaximize = 0xF030;
    private const nint ScRestore = 0xF120;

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
            nint desiredStyle = currentStyle | RequiredAnimationStyles;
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

            int transitionsDisabled = 0;
            _ = DwmSetWindowAttribute(
                hwnd,
                DwmwaTransitionsForceDisabled,
                ref transitionsDisabled,
                sizeof(int));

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
