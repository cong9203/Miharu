using Avalonia.Controls;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class PixivArtistProfileView : UserControl
{
    public PixivArtistProfileView()
    {
        InitializeComponent();
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (PART_ScrollViewer is not null
            && DataContext is PixivArtistProfileViewModel vm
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
