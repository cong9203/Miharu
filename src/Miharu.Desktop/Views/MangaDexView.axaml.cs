using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class MangaDexView : UserControl
{
    public MangaDexView()
    {
        InitializeComponent();
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (PART_HeaderBlur is not null && PART_ScrollViewer is not null)
        {
            PART_HeaderBlur.IsScrolled = PART_ScrollViewer.Offset.Y > 0.5;
        }

        if (PART_ScrollViewer is not null
            && DataContext is MangaDexViewModel vm
            && vm.ShowLoadMoreButton
            && !vm.IsLoading
            && !vm.IsLoadingMore
            && PART_ScrollViewer.Extent.Height > PART_ScrollViewer.Viewport.Height
            && PART_ScrollViewer.Offset.Y >= PART_ScrollViewer.Extent.Height - PART_ScrollViewer.Viewport.Height - 240)
        {
            _ = vm.LoadMoreCommand.ExecuteAsync(null);
        }
    }

    private void OnUpdateRowLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: MangaDexUpdateItemViewModel item })
        {
            item.EnsureCoverLoaded();
        }
    }

    private void OnActionButtonClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnUpdateRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Control sourceControl && sourceControl.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if (sender is Control { DataContext: MangaDexUpdateItemViewModel item } &&
            item.OpenMangaCommand.CanExecute(null))
        {
            item.OpenMangaCommand.Execute(null);
            e.Handled = true;
        }
    }
}
