using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class MangaDexDetailView : UserControl
{
    private const double MinHeroMaxHeight = 160.0;
    private const double MaxHeroMaxHeight = 260.0;
    private const double HeroHeightRatio = 0.34;

    public MangaDexDetailView()
    {
        InitializeComponent();
        SizeChanged += OnViewSizeChanged;
    }

    private void OnViewSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (PART_HeroScrollViewer is not null && e.NewSize.Height > 0)
        {
            PART_HeroScrollViewer.MaxHeight = Math.Clamp(e.NewSize.Height * HeroHeightRatio, MinHeroMaxHeight, MaxHeroMaxHeight);
        }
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
}
