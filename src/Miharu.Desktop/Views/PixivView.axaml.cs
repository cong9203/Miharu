using System.ComponentModel;
using Avalonia.Controls;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class PixivView : UserControl
{
    private PixivViewModel? _boundViewModel;

    public PixivView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += OnDetached;
        AttachedToVisualTree += OnAttached;
    }

    private void OnAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            RefreshActiveScrollBlur();
        }
    }

    private void OnDetached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundViewModel = DataContext as PixivViewModel;
        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            RefreshActiveScrollBlur();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PixivViewModel.ActiveTab)
            or nameof(PixivViewModel.IsSearchActive))
        {
            RefreshActiveScrollBlur();
        }
    }

    private void OnChildScrollBlurChanged(object? sender, bool isScrolled)
    {
        if (PART_HeaderBlur is null || sender is not Control control)
        {
            return;
        }

        if (control.IsVisible)
        {
            PART_HeaderBlur.IsScrolled = isScrolled;
        }
    }

    private void RefreshActiveScrollBlur()
    {
        if (PART_HeaderBlur is null || _boundViewModel is null)
        {
            return;
        }

        bool isScrolled = _boundViewModel.IsSearchActive
            ? PART_SearchView?.IsScrolled ?? false
            : _boundViewModel.ActiveTab switch
            {
                PixivBrowseTab.Saved => PART_SavedView?.IsScrolled ?? false,
                PixivBrowseTab.Following => PART_FollowingView?.IsScrolled ?? false,
                PixivBrowseTab.FavoriteTags => PART_FavoriteTagsView?.IsScrolled ?? false,
                _ => PART_RankingsView?.IsScrolled ?? false
            };

        PART_HeaderBlur.IsScrolled = isScrolled;
    }
}
