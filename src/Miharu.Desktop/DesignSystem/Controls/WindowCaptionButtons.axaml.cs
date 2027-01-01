using Avalonia.Controls;
using Avalonia.Interactivity;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Reusable Windows 11 custom titlebar caption buttons (Minimize, Maximize/Restore, Close)
/// for pinned detail view headers, using <see cref="Win32WindowAnimationHelper"/>.
/// </summary>
public partial class WindowCaptionButtons : UserControl
{
    public WindowCaptionButtons()
    {
        InitializeComponent();
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            Win32WindowAnimationHelper.Minimize(window);
        }
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            Win32WindowAnimationHelper.ToggleMaximizeRestore(window);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Close();
        }
    }
}
