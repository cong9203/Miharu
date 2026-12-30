using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Card and List-row ViewModel for a MangaDex title in <c>MangaDexView</c>, supporting
/// offline-first saved status, unread chapter badges, and quick Save/Unsave toggling.
/// </summary>
public sealed partial class MangaDexCardViewModel : ObservableObject
{
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly Action<MangaDexManga> _openDetail;
    private readonly Func<MangaDexCardViewModel, Task>? _toggleSaveAsync;
    private bool _coverLoadStarted;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isSmallViewMode;

    [ObservableProperty]
    private bool _isSaved;

    [ObservableProperty]
    private int _unreadCount;

    [ObservableProperty]
    private bool _isSaving;

    public MangaDexCardViewModel(
        MangaDexManga manga,
        MangaDexRemoteImageLoader imageLoader,
        Action<MangaDexManga> openDetail,
        bool isSmallViewMode = false,
        bool isSaved = false,
        int unreadCount = 0,
        Func<MangaDexCardViewModel, Task>? toggleSaveAsync = null)
    {
        ArgumentNullException.ThrowIfNull(manga);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openDetail);

        Manga = manga;
        _imageLoader = imageLoader;
        _openDetail = openDetail;
        _toggleSaveAsync = toggleSaveAsync;
        _isSmallViewMode = isSmallViewMode;
        _isSaved = isSaved;
        _unreadCount = Math.Max(0, unreadCount);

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
    public bool HasUnreadBadge => UnreadCount > 0;
    public string UnreadBadgeText => UnreadCount > 99 ? "99+" : UnreadCount.ToString(CultureInfo.InvariantCulture);
    public string SaveButtonLabel => IsSaved ? "Saved" : "Save";
    public string SaveTooltip => IsSaved ? "Remove from Saved" : "Save to MangaDex";
    public bool CanToggleSave => _toggleSaveAsync is not null;

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnIsSavedChanged(bool value)
    {
        OnPropertyChanged(nameof(SaveButtonLabel));
        OnPropertyChanged(nameof(SaveTooltip));
    }
    partial void OnUnreadCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUnreadBadge));
        OnPropertyChanged(nameof(UnreadBadgeText));
    }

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

    [RelayCommand]
    private async Task ToggleSaveAsync()
    {
        if (_toggleSaveAsync is null || IsSaving)
        {
            return;
        }

        IsSaving = true;
        try
        {
            await _toggleSaveAsync(this).ConfigureAwait(true);
        }
        finally
        {
            IsSaving = false;
        }
    }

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
