using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Reusable card &amp; list row ViewModel for an online Pixiv artwork across Saved, Following,
/// Favorite Tag, Rankings, Search, Artist Profile, and Related Artworks views.
/// </summary>
public sealed partial class PixivArtworkCardViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long>? _readArtwork;
    private readonly Func<PixivArtworkCardViewModel, Task> _toggleSave;
    private readonly PixivDownloadBridge? _downloadBridge;
    private int _coverRequested;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isSaved;

    [ObservableProperty]
    private bool _isSmallView;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private DownloadJobStatus? _downloadStatus;

    public PixivArtworkCardViewModel(
        PixivArtwork artwork,
        bool isSaved,
        PixivRemoteImageLoader imageLoader,
        Action<PixivArtwork?, long> openArtwork,
        Func<PixivArtworkCardViewModel, Task> toggleSave,
        int? rankPosition = null,
        Action<PixivArtwork?, long>? readArtwork = null,
        int originalOrderIndex = 0,
        bool isSmallView = false,
        PixivDownloadBridge? downloadBridge = null)
    {
        ArgumentNullException.ThrowIfNull(artwork);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openArtwork);
        ArgumentNullException.ThrowIfNull(toggleSave);

        Artwork = artwork;
        ArtworkId = artwork.Id;
        Title = artwork.Title;
        ArtistId = artwork.Artist.Id;
        ArtistName = artwork.Artist.Name;
        ThumbnailUrl = artwork.ThumbnailUrl;
        PageCount = Math.Max(1, artwork.PageCount);
        XRestrict = artwork.XRestrict;
        RankPosition = rankPosition;
        AddedAtUtc = artwork.CreatedAtUtc;
        OriginalOrderIndex = originalOrderIndex;
        TagNames = ExtractTagNames(artwork.Tags);

        _isSaved = isSaved;
        _isSmallView = isSmallView;
        _imageLoader = imageLoader;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _toggleSave = toggleSave;
        _downloadBridge = downloadBridge;
        _downloadStatus = downloadBridge?.GetArtworkDownloadStatus(artwork.Id);

        BeginLoadCover();
    }

    public PixivArtworkCardViewModel(
        PixivSavedArtworkRecord savedRecord,
        PixivRemoteImageLoader imageLoader,
        Action<PixivArtwork?, long> openArtwork,
        Func<PixivArtworkCardViewModel, Task> toggleSave,
        Action<PixivArtwork?, long>? readArtwork = null,
        int originalOrderIndex = 0,
        bool isSmallView = false,
        PixivDownloadBridge? downloadBridge = null)
    {
        ArgumentNullException.ThrowIfNull(savedRecord);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openArtwork);
        ArgumentNullException.ThrowIfNull(toggleSave);

        Artwork = null;
        ArtworkId = savedRecord.ArtworkId;
        Title = savedRecord.Title;
        ArtistId = savedRecord.ArtistId;
        ArtistName = savedRecord.ArtistName;
        ThumbnailUrl = savedRecord.ThumbnailUrl;
        PageCount = Math.Max(1, savedRecord.PageCount);
        XRestrict = savedRecord.XRestrict;
        AddedAtUtc = savedRecord.SavedAtUtc;
        OriginalOrderIndex = originalOrderIndex;
        TagNames = [];

        _isSaved = true;
        _isSmallView = isSmallView;
        _imageLoader = imageLoader;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _toggleSave = toggleSave;
        _downloadBridge = downloadBridge;
        _downloadStatus = downloadBridge?.GetArtworkDownloadStatus(savedRecord.ArtworkId);

        BeginLoadCover();
    }

    public PixivArtwork? Artwork { get; }
    public long ArtworkId { get; }
    public string Title { get; }
    public long ArtistId { get; }
    public string ArtistName { get; }
    public string ThumbnailUrl { get; }
    public int PageCount { get; }
    public int XRestrict { get; }
    public int? RankPosition { get; }
    public DateTimeOffset AddedAtUtc { get; }
    public int OriginalOrderIndex { get; }
    public IReadOnlyList<string> TagNames { get; }

    public bool HasCover => CoverBitmap is not null;
    public bool IsMultiPage => PageCount > 1;
    public string PageCountText => PageCount.ToString(CultureInfo.InvariantCulture);
    public string PageCountBadgeText => $"{PageCount.ToString(CultureInfo.InvariantCulture)}p";
    public bool IsR18 => XRestrict > 0;
    public bool HasRank => RankPosition is > 0;
    public string RankText => RankPosition is > 0 ? $"#{RankPosition.Value.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
    public bool HasProgress => ProgressPercent > 0.01;
    public string SaveTooltip => IsSaved ? "Remove from Saved" : "Save artwork in Miharu";
    public string SaveButtonText => IsSaved ? "Saved" : "Save";

    public bool IsDownloadActiveOrQueued =>
        DownloadStatus is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging;

    public bool IsDownloadCompleted => DownloadStatus == DownloadJobStatus.Completed;

    public bool IsDownloadHighlighted => IsDownloadActiveOrQueued || IsDownloadCompleted;

    public MiharuIconKind DownloadIcon => IsDownloadCompleted
        ? MiharuIconKind.Check
        : MiharuIconKind.DownloadSimple;

    public string DownloadButtonText => DownloadStatus switch
    {
        DownloadJobStatus.Queued => "Queued",
        DownloadJobStatus.Downloading or DownloadJobStatus.Packaging => "Downloading",
        DownloadJobStatus.Paused => "Paused",
        DownloadJobStatus.Completed => "Downloaded",
        _ => "Download"
    };

    public string DownloadTooltip => DownloadStatus switch
    {
        DownloadJobStatus.Queued => "Queued — click to view in Downloader",
        DownloadJobStatus.Downloading or DownloadJobStatus.Packaging => "Downloading — click to view in Downloader",
        DownloadJobStatus.Paused => "Paused — click to view in Downloader",
        DownloadJobStatus.Completed => "Downloaded — click to download again",
        _ => "Download artwork"
    };

    public PixivSavedArtworkRecord ToSavedRecord() =>
        new(
            ArtworkId: ArtworkId,
            Title: Title,
            ArtistId: ArtistId,
            ArtistName: ArtistName,
            ThumbnailUrl: ThumbnailUrl,
            PageCount: PageCount,
            XRestrict: XRestrict,
            SavedAtUtc: DateTimeOffset.UtcNow);

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    partial void OnIsSavedChanged(bool value)
    {
        OnPropertyChanged(nameof(SaveTooltip));
        OnPropertyChanged(nameof(SaveButtonText));
    }

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(HasProgress));

    partial void OnDownloadStatusChanged(DownloadJobStatus? value)
    {
        OnPropertyChanged(nameof(IsDownloadActiveOrQueued));
        OnPropertyChanged(nameof(IsDownloadCompleted));
        OnPropertyChanged(nameof(IsDownloadHighlighted));
        OnPropertyChanged(nameof(DownloadIcon));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(DownloadTooltip));
    }

    [RelayCommand]
    private void Open() => _openArtwork(Artwork, ArtworkId);

    [RelayCommand]
    private void ReadDirect()
    {
        if (_readArtwork is not null)
        {
            _readArtwork(Artwork, ArtworkId);
            return;
        }

        _openArtwork(Artwork, ArtworkId);
    }

    [RelayCommand]
    private Task ToggleSaveAsync() => _toggleSave(this);

    [RelayCommand]
    private Task DownloadAsync() =>
        _downloadBridge?.EnqueuePixivArtworkAsync(Artwork, ArtworkId, Title, ArtistName, PageCount)
        ?? Task.CompletedTask;

    private static IReadOnlyList<string> ExtractTagNames(IReadOnlyList<PixivTag> tags)
    {
        if (tags.Count == 0)
        {
            return [];
        }

        var result = new List<string>(tags.Count * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < tags.Count; i++)
        {
            PixivTag tag = tags[i];
            if (!string.IsNullOrWhiteSpace(tag.Name) && seen.Add(tag.Name.Trim()))
            {
                result.Add(tag.Name.Trim());
            }

            if (!string.IsNullOrWhiteSpace(tag.TranslatedName) && seen.Add(tag.TranslatedName.Trim()))
            {
                result.Add(tag.TranslatedName.Trim());
            }
        }

        return result;
    }

    private void BeginLoadCover()
    {
        if (string.IsNullOrWhiteSpace(ThumbnailUrl) || Interlocked.Exchange(ref _coverRequested, 1) != 0)
        {
            return;
        }

        _ = LoadCoverCoreAsync();
    }

    private async Task LoadCoverCoreAsync()
    {
        Bitmap? bitmap = await _imageLoader.LoadAsync(ThumbnailUrl).ConfigureAwait(false);
        if (bitmap is not null)
        {
            Dispatcher.UIThread.Post(() => CoverBitmap = bitmap);
        }
    }
}
