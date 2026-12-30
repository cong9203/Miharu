using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Miharu.Desktop.ViewModels;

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

    private void OnRelatedCardLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: MangaDexRelatedCardViewModel vm })
        {
            vm.EnsureCoverLoaded();
        }
    }

    private void OnCoverGalleryItemLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: MangaDexCoverGalleryItemViewModel vm })
        {
            vm.EnsureThumbnailLoaded();
        }
    }

    private void OnCoversScrimPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MangaDexDetailViewModel vm)
        {
            vm.CloseCoversModalCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnCoverPreviewScrimPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MangaDexDetailViewModel vm)
        {
            vm.CloseCoverPreviewCommand.Execute(null);
            e.Handled = true;
        }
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
