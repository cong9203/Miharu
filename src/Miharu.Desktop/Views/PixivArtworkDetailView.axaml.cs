using Avalonia.Controls;
using Avalonia.Interactivity;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.Views;

public partial class PixivArtworkDetailView : UserControl
{
    public PixivArtworkDetailView()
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
