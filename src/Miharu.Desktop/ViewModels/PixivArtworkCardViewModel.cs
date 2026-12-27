using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Pixiv;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Reusable card ViewModel for an online Pixiv artwork across Saved, Following, Favorite Tag,
/// Rankings, Search, Artist Profile, and Related Artworks grids.
/// </summary>
public sealed partial class PixivArtworkCardViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Func<PixivArtworkCardViewModel, Task> _toggleSave;
    private int _coverRequested;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isSaved;

    public PixivArtworkCardViewModel(
        PixivArtwork artwork,
        bool isSaved,
        PixivRemoteImageLoader imageLoader,
        Action<PixivArtwork?, long> openArtwork,
        Func<PixivArtworkCardViewModel, Task> toggleSave,
        int? rankPosition = null)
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

        _isSaved = isSaved;
        _imageLoader = imageLoader;
        _openArtwork = openArtwork;
        _toggleSave = toggleSave;

        BeginLoadCover();
    }

    public PixivArtworkCardViewModel(
        PixivSavedArtworkRecord savedRecord,
        PixivRemoteImageLoader imageLoader,
        Action<PixivArtwork?, long> openArtwork,
        Func<PixivArtworkCardViewModel, Task> toggleSave)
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

        _isSaved = true;
        _imageLoader = imageLoader;
        _openArtwork = openArtwork;
        _toggleSave = toggleSave;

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

    public bool HasCover => CoverBitmap is not null;
    public bool IsMultiPage => PageCount > 1;
    public string PageCountText => PageCount.ToString(CultureInfo.InvariantCulture);
    public bool IsR18 => XRestrict > 0;
    public bool HasRank => RankPosition is > 0;
    public string RankText => RankPosition is > 0 ? $"#{RankPosition.Value.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
    public string SaveTooltip => IsSaved ? "Remove from Saved" : "Save artwork in Miharu";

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

    partial void OnIsSavedChanged(bool value) => OnPropertyChanged(nameof(SaveTooltip));

    [RelayCommand]
    private void Open() => _openArtwork(Artwork, ArtworkId);

    [RelayCommand]
    private Task ToggleSaveAsync() => _toggleSave(this);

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
