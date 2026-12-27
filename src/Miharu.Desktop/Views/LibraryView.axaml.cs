using Avalonia;
using Avalonia.Controls;

namespace Miharu.Desktop.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();

        if (PART_FolderScrollViewer is not null)
        {
            PART_FolderScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }

        if (PART_SeriesScrollViewer is not null)
        {
            PART_SeriesScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        UpdateHeaderBlurState();
    }

    private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            UpdateHeaderBlurState();
        }
    }

    private void UpdateHeaderBlurState()
    {
        if (PART_HeaderBlur is null)
        {
            return;
        }

        bool folderScrolled = PART_FolderScrollViewer is { IsVisible: true } folder && folder.Offset.Y > 0.5;
        bool seriesScrolled = PART_SeriesScrollViewer is { IsVisible: true } series && series.Offset.Y > 0.5;
        PART_HeaderBlur.IsScrolled = folderScrolled || seriesScrolled;
    }
}
