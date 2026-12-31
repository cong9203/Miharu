using Avalonia.Controls;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class PixivFollowingView : UserControl
{
    public event EventHandler<bool>? ScrollBlurChanged;

    public bool IsScrolled { get; private set; }

    public PixivFollowingView()
    {
        InitializeComponent();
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
            && DataContext is PixivFollowingViewModel vm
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
