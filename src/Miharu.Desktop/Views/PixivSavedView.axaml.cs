using Avalonia;
using Avalonia.Controls;

namespace Miharu.Desktop.Views;

public partial class PixivSavedView : UserControl
{
    public event EventHandler<bool>? ScrollBlurChanged;

    public bool IsScrolled { get; private set; }

    public PixivSavedView()
    {
        InitializeComponent();

        if (PART_ArtworksScrollViewer is not null)
        {
            PART_ArtworksScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }

        if (PART_ArtistsScrollViewer is not null)
        {
            PART_ArtistsScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateHeaderBlur();

    private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            UpdateHeaderBlur();
        }
    }

    private void UpdateHeaderBlur()
    {
        bool artworksScrolled = PART_ArtworksScrollViewer is { IsVisible: true } a && a.Offset.Y > 0.5;
        bool artistsScrolled = PART_ArtistsScrollViewer is { IsVisible: true } b && b.Offset.Y > 0.5;
        bool next = artworksScrolled || artistsScrolled;
        if (IsScrolled != next)
        {
            IsScrolled = next;
            ScrollBlurChanged?.Invoke(this, next);
        }
    }
}
