using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Clean Manga Card ViewModel wrapping a <see cref="Series"/>, aggregate chapter progress,
/// asynchronous WebP cover loading, and persistent favorite toggling.
/// </summary>
public sealed partial class SeriesCardViewModel : ObservableObject
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly Action<SeriesCardViewModel> _openSeries;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public SeriesCardViewModel(
        Series series,
        SeriesProgressSummary? progress,
        LibraryOrchestrator orchestrator,
        Action<SeriesCardViewModel> openSeries,
        string? categoryFolder = null,
        bool isGlassTransparencyEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(openSeries);

        _orchestrator = orchestrator;
        _openSeries = openSeries;

        Series = series;
        SeriesId = series.Id;
        CategoryFolder = categoryFolder;
        _isGlassTransparencyEnabled = isGlassTransparencyEnabled;
        Title = series.Title;
        SortTitle = series.SortTitle;
        Author = series.Author;
        SeriesName = series.SeriesName;
        Tags = series.Tags;
        Year = series.Year;
        Characters = series.Characters;
        CoverPath = series.CoverPath;
        DominantColorHex = series.DominantColorHex;
        CreatedAtUtc = series.CreatedAtUtc;

        TotalChapters = progress?.TotalChapters ?? 0;
        CompletedChapters = progress?.CompletedChapters ?? 0;
        LastReadAtUtc = progress?.LastReadAtUtc;

        ProgressRatio = TotalChapters > 0
            ? Math.Clamp((double)CompletedChapters / TotalChapters, 0.0, 1.0)
            : 0.0;
        ProgressPercent = ProgressRatio * 100.0;
        HasProgress = TotalChapters > 0 && CompletedChapters > 0;

        _isFavorite = series.IsFavorite;
    }

    public Series Series { get; }

    public Guid SeriesId { get; }

    public string? CategoryFolder { get; }

    public string Title { get; }

    public string SortTitle { get; }

    public string? Author { get; }

    public string? SeriesName { get; }

    public string? Tags { get; }

    public int? Year { get; }

    public string? Characters { get; }

    public string? CoverPath { get; }

    public string? DominantColorHex { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset? LastReadAtUtc { get; }

    public int TotalChapters { get; }

    public int CompletedChapters { get; }

    public double ProgressRatio { get; }

    public double ProgressPercent { get; }

    public bool HasProgress { get; }

    public bool HasCover => CoverBitmap is not null;

    public string FavoriteTooltip => IsFavorite ? "Remove from Favorites" : "Add to Favorites";

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteTooltip));

    /// <summary>
    /// Synchronizes favorite state when toggled from another view (e.g. Library vs. Favorites).
    /// </summary>
    public void SyncFavoriteState(bool isFavorite) => IsFavorite = isFavorite;

    /// <summary>
    /// Asynchronously loads the cached WebP cover thumbnail off the UI thread.
    /// </summary>
    public async Task LoadCoverAsync(AsyncCoverImageLoader coverLoader, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(CoverPath))
        {
            return;
        }

        Bitmap? bitmap = await coverLoader.LoadAsync(CoverPath, cancellationToken).ConfigureAwait(false);
        if (bitmap is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                CoverBitmap = bitmap;
            }
        });
    }

    [RelayCommand]
    private void Open() => _openSeries(this);

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        bool previous = IsFavorite;
        bool target = !previous;
        IsFavorite = target;

        try
        {
            await _orchestrator.SetFavoriteAsync(SeriesId, target).ConfigureAwait(true);
        }
        catch (Exception)
        {
            IsFavorite = previous;
        }
    }
}
