using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Lightweight tile ViewModel for the virtualized horizontal Reader Page Thumbnail Strip.
/// </summary>
public sealed partial class ReaderThumbnailItemViewModel : ObservableObject
{
    public ReaderThumbnailItemViewModel(Guid chapterId, int pageIndex)
    {
        ChapterId = chapterId;
        PageIndex = pageIndex;
        PageNumberText = (pageIndex + 1).ToString(CultureInfo.InvariantCulture);
    }

    public Guid ChapterId { get; }

    public int PageIndex { get; }

    public string PageNumberText { get; }

    public string PageTooltipText => $"Page {PageNumberText}";

    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _isCurrentPage;

    [ObservableProperty]
    private bool _isLoading;

    public bool HasThumbnail => Thumbnail is not null;

    internal bool IsRealized { get; set; }

    internal bool HasPinnedCacheRef { get; set; }

    internal CancellationTokenSource? LoadCts { get; set; }

    partial void OnThumbnailChanged(Bitmap? value) => OnPropertyChanged(nameof(HasThumbnail));
}
