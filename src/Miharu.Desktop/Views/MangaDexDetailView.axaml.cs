using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Miharu.Desktop.Views;

public partial class MangaDexDetailView : UserControl
{
    public MangaDexDetailView()
    {
        InitializeComponent();
    }

    private void OnActionButtonClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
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
