using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Card and List-row ViewModel for a MangaDex title in <c>MangaDexView</c>.
/// </summary>
public sealed partial class MangaDexCardViewModel : ObservableObject
{
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly Action<MangaDexManga> _openDetail;
    private bool _coverLoadStarted;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isSmallViewMode;

    public MangaDexCardViewModel(
        MangaDexManga manga,
        MangaDexRemoteImageLoader imageLoader,
        Action<MangaDexManga> openDetail,
        bool isSmallViewMode = false)
    {
        ArgumentNullException.ThrowIfNull(manga);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openDetail);

        Manga = manga;
        _imageLoader = imageLoader;
        _openDetail = openDetail;
        _isSmallViewMode = isSmallViewMode;

        Title = manga.Title;
        Subtitle = BuildSubtitle(manga);
        StatusLabel = manga.StatusDisplayLabel;
        RatingLabel = manga.RatingDisplayLabel;
        IsAdultRating = manga.IsAdultRating;
        IsOngoing = string.Equals(manga.Status, "ongoing", StringComparison.OrdinalIgnoreCase);
        IsCompleted = string.Equals(manga.Status, "completed", StringComparison.OrdinalIgnoreCase);
    }

    public MangaDexManga Manga { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string StatusLabel { get; }
    public string RatingLabel { get; }
    public bool IsAdultRating { get; }
    public bool IsOngoing { get; }
    public bool IsCompleted { get; }
    public bool HasCover => CoverBitmap is not null;

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    public void EnsureCoverLoaded()
    {
        if (_coverLoadStarted || string.IsNullOrWhiteSpace(Manga.CoverThumbnailUrl))
        {
            return;
        }

        _coverLoadStarted = true;
        _ = LoadCoverAsync(Manga.CoverThumbnailUrl);
    }

    [RelayCommand]
    private void OpenDetail() => _openDetail(Manga);

    private async Task LoadCoverAsync(string coverUrl)
    {
        Bitmap? bitmap = await _imageLoader.LoadAsync(coverUrl).ConfigureAwait(false);
        if (bitmap is not null)
        {
            Dispatcher.UIThread.Post(() => CoverBitmap = bitmap, DispatcherPriority.Background);
        }
    }

    private static string BuildSubtitle(MangaDexManga manga)
    {
        string? creator = manga.PrimaryCreator;
        if (!string.IsNullOrWhiteSpace(creator) && manga.Year is > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{creator} · {manga.Year.Value}");
        }

        if (!string.IsNullOrWhiteSpace(creator))
        {
            return creator;
        }

        if (manga.Year is > 0)
        {
            return manga.Year.Value.ToString(CultureInfo.InvariantCulture);
        }

        return manga.StatusDisplayLabel;
    }
}
