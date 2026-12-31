using Avalonia.Controls;
using Avalonia.Input;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class PixivFavoriteTagsView : UserControl
{
    public event EventHandler<bool>? ScrollBlurChanged;

    public bool IsScrolled { get; private set; }

    public PixivFavoriteTagsView()
    {
        InitializeComponent();
    }

    private void OnNewTagKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is PixivFavoriteTagsViewModel vm)
        {
            _ = vm.AddTagAsync();
            e.Handled = true;
        }
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (PART_ScrollViewer is not null)
        {
            bool next = PART_ScrollViewer.Offset.Y > 0.5;
            if (IsScrolled != next)
            {
                IsScrolled = next;
                ScrollBlurChanged?.Invoke(this, next);
            }
        }

        if (PART_ScrollViewer is not null
            && DataContext is PixivFavoriteTagsViewModel vm
            && vm.CanLoadMore
            && !vm.IsLoading
            && !vm.IsLoadingMore
            && PART_ScrollViewer.Extent.Height > PART_ScrollViewer.Viewport.Height
            && PART_ScrollViewer.Offset.Y >= PART_ScrollViewer.Extent.Height - PART_ScrollViewer.Viewport.Height - 240)
        {
            _ = vm.LoadMoreAsync();
        }
    }
}
