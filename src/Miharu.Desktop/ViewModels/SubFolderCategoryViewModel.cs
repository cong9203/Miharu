using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Represents a top-level subfolder category card (or the built-in "All Series" card)
/// displayed in the folder-first Library view.
/// </summary>
public sealed partial class SubFolderCategoryViewModel : ObservableObject
{
    private readonly Action<SubFolderCategoryViewModel> _openCategory;

    [ObservableProperty]
    private Bitmap? _previewCoverBitmap;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public SubFolderCategoryViewModel(
        string name,
        string categoryKey,
        bool isAllSeries,
        int seriesCount,
        string? previewCoverPath,
        bool isGlassTransparencyEnabled,
        Action<SubFolderCategoryViewModel> openCategory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryKey);
        ArgumentNullException.ThrowIfNull(openCategory);

        Name = name;
        CategoryKey = categoryKey;
        IsAllSeries = isAllSeries;
        SeriesCount = seriesCount;
        SeriesCountLabel = seriesCount == 1 ? "1 series" : $"{seriesCount} series";
        PreviewCoverPath = previewCoverPath;
        _isGlassTransparencyEnabled = isGlassTransparencyEnabled;
        _openCategory = openCategory;
    }

    public string Name { get; }

    public string CategoryKey { get; }

    public bool IsAllSeries { get; }

    public int SeriesCount { get; }

    public string SeriesCountLabel { get; }

    public string? PreviewCoverPath { get; }

    public bool HasPreviewCover => PreviewCoverBitmap is not null;

    partial void OnPreviewCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPreviewCover));

    public async Task LoadPreviewCoverAsync(AsyncCoverImageLoader coverLoader, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(PreviewCoverPath))
        {
            return;
        }

        Bitmap? bitmap = await coverLoader.LoadAsync(PreviewCoverPath, cancellationToken).ConfigureAwait(false);
        if (bitmap is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                PreviewCoverBitmap = bitmap;
            }
        });
    }

    [RelayCommand]
    private void Open() => _openCategory(this);
}
