using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Interactive tag chip on Artwork Detail: clicking the tag searches by tag, while the heart toggles Favorite Tags.
/// </summary>
public sealed partial class PixivDetailTagChipViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isFavorited;

    public PixivDetailTagChipViewModel(
        PixivTag tag,
        bool isFavorited,
        IRelayCommand searchCommand,
        IRelayCommand toggleFavoriteCommand)
    {
        Tag = tag;
        _isFavorited = isFavorited;
        SearchCommand = searchCommand;
        ToggleFavoriteCommand = toggleFavoriteCommand;
    }

    public PixivTag Tag { get; }
    public string Name => Tag.Name;
    public string? TranslatedName => Tag.TranslatedName;
    public string DisplayLabel => !string.IsNullOrWhiteSpace(Tag.TranslatedName)
        && !string.Equals(Tag.TranslatedName, Tag.Name, StringComparison.OrdinalIgnoreCase)
        ? $"{Tag.Name} · {Tag.TranslatedName}"
        : Tag.Name;

    public string FavoriteTooltip => IsFavorited ? "Remove from Favorite Tags" : "Add to Favorite Tags";

    public IRelayCommand SearchCommand { get; }
    public IRelayCommand ToggleFavoriteCommand { get; }

    partial void OnIsFavoritedChanged(bool value) => OnPropertyChanged(nameof(FavoriteTooltip));
}

/// <summary>
/// ViewModel for Pixiv Artwork Detail: follows SeriesDetailsView visual language (auto-hidden Top Card,
/// adaptive cover tint, stat badges, clickable Artist -> Artist Profile, clickable Tags + Favorite heart,
/// Read Online / Save Artwork / Save Artist actions, and Related Artworks section; no Edit Metadata).
/// </summary>
public sealed partial class PixivArtworkDetailViewModel : ObservableObject, IDisposable
{
    private readonly long _artworkId;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivStorageRepository _storage;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action _navigateBack;
    private readonly Action<PixivArtwork> _readOnline;
    private readonly Action<long, PixivArtistSummary?> _openArtistProfile;
    private readonly Action<string> _searchByTag;
    private readonly Action<PixivArtwork?, long> _openRelatedArtwork;
    private readonly Action _openPixivSettings;

    private CancellationTokenSource? _loadCts;
    private string? _relatedNextUrl;
    private bool _disposed;

    [ObservableProperty]
    private PixivArtwork? _artwork;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private Bitmap? _artistAvatarBitmap;

    [ObservableProperty]
    private bool _isLoading = true;

    [ObservableProperty]
    private bool _isLoadingRelated;

    [ObservableProperty]
    private bool _isLoadingMoreRelated;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isArtworkSaved;

    [ObservableProperty]
    private bool _isArtistSaved;

    [ObservableProperty]
    private bool _canLoadMoreRelated;

    [ObservableProperty]
    private string? _relatedErrorMessage;

    [ObservableProperty]
    private DownloadJobStatus? _downloadStatus;

    public PixivArtworkDetailViewModel(
        PixivArtwork? initialArtwork,
        long artworkId,
        string backLabel,
        IPixivApiClient apiClient,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action navigateBack,
        Action<PixivArtwork> readOnline,
        Action<long, PixivArtistSummary?> openArtistProfile,
        Action<string> searchByTag,
        Action<PixivArtwork?, long> openRelatedArtwork,
        Action openPixivSettings)
    {
        _artworkId = initialArtwork?.Id ?? artworkId;
        BackLabel = backLabel;
        _apiClient = apiClient;
        _storage = storage;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _navigateBack = navigateBack;
        _readOnline = readOnline;
        _openArtistProfile = openArtistProfile;
        _searchByTag = searchByTag;
        _openRelatedArtwork = openRelatedArtwork;
        _openPixivSettings = openPixivSettings;

        if (initialArtwork is not null)
        {
            _artwork = initialArtwork;
        }

        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged += OnSavedArtistsChanged;
        _syncBus.FavoriteTagsChanged += OnFavoriteTagsChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;
        _downloadStatus = _syncBus.DownloadBridge?.GetArtworkDownloadStatus(_artworkId);

        _ = LoadAsync();
    }

    public string BackLabel { get; }
    public string? DominantColorHex { get; private set; }

    public ObservableCollection<PixivDetailTagChipViewModel> Tags { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> RelatedArtworks { get; } = [];

    public bool HasArtwork => Artwork is not null;
    public bool HasCover => CoverBitmap is not null;
    public bool HasArtistAvatar => ArtistAvatarBitmap is not null;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasCaption => !string.IsNullOrWhiteSpace(Artwork?.Caption);
    public bool HasTags => Tags.Count > 0;
    public bool HasRelatedArtworks => RelatedArtworks.Count > 0;
    public bool HasRelatedError => !string.IsNullOrWhiteSpace(RelatedErrorMessage);
    public bool ShowEmptyRelated => HasArtwork && !IsLoadingRelated && !HasRelatedError && !HasRelatedArtworks;
    public bool IsR18 => Artwork?.IsR18 == true;
    public bool IsUgoira => Artwork?.IsUgoira == true;

    public string Title => Artwork?.Title ?? $"Artwork #{_artworkId.ToString(CultureInfo.InvariantCulture)}";
    public string ArtistName => Artwork?.Artist.Name ?? string.Empty;
    public string Caption => Artwork?.Caption ?? string.Empty;

    public string PageCountBadgeText => Artwork is null
        ? string.Empty
        : (Artwork.PageCount == 1 ? "1 page" : $"{Artwork.PageCount.ToString(CultureInfo.InvariantCulture)} pages");

    public string ViewsBadgeText => Artwork is null
        ? string.Empty
        : $"{Artwork.TotalView.ToString("N0", CultureInfo.InvariantCulture)} views";

    public string BookmarksBadgeText => Artwork is null
        ? string.Empty
        : $"{Artwork.TotalBookmarks.ToString("N0", CultureInfo.InvariantCulture)} bookmarks";

    public string CreatedDateBadgeText => Artwork is null
        ? string.Empty
        : Artwork.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public string SaveArtworkLabel => IsArtworkSaved ? "Saved Artwork" : "Save Artwork";
    public string SaveArtistLabel => IsArtistSaved ? "Saved Artist" : "Save Artist";

    public bool IsDownloadActiveOrQueued =>
        DownloadStatus is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Packaging;

    public bool IsDownloadCompleted => DownloadStatus == DownloadJobStatus.Completed;
    public bool IsDownloadHighlighted => IsDownloadActiveOrQueued || IsDownloadCompleted;

    public MiharuIconKind DownloadIcon => IsDownloadCompleted
        ? MiharuIconKind.Check
        : MiharuIconKind.DownloadSimple;

    public string DownloadButtonLabel => DownloadStatus switch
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

    partial void OnArtworkChanged(PixivArtwork? value)
    {
        OnPropertyChanged(nameof(HasArtwork));
        OnPropertyChanged(nameof(ShowEmptyRelated));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ArtistName));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(HasCaption));
        OnPropertyChanged(nameof(IsR18));
        OnPropertyChanged(nameof(IsUgoira));
        OnPropertyChanged(nameof(PageCountBadgeText));
        OnPropertyChanged(nameof(ViewsBadgeText));
        OnPropertyChanged(nameof(BookmarksBadgeText));
        OnPropertyChanged(nameof(CreatedDateBadgeText));
        ReadOnlineCommand.NotifyCanExecuteChanged();
        DownloadArtworkCommand.NotifyCanExecuteChanged();
        OpenArtistProfileCommand.NotifyCanExecuteChanged();
    }

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnArtistAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasArtistAvatar));
    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsArtworkSavedChanged(bool value) => OnPropertyChanged(nameof(SaveArtworkLabel));
    partial void OnIsArtistSavedChanged(bool value) => OnPropertyChanged(nameof(SaveArtistLabel));

    partial void OnDownloadStatusChanged(DownloadJobStatus? value)
    {
        OnPropertyChanged(nameof(IsDownloadActiveOrQueued));
        OnPropertyChanged(nameof(IsDownloadCompleted));
        OnPropertyChanged(nameof(IsDownloadHighlighted));
        OnPropertyChanged(nameof(DownloadIcon));
        OnPropertyChanged(nameof(DownloadButtonLabel));
        OnPropertyChanged(nameof(DownloadTooltip));
    }
    partial void OnIsLoadingRelatedChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyRelated));
    partial void OnRelatedErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasRelatedError));
        OnPropertyChanged(nameof(ShowEmptyRelated));
    }

    [RelayCommand]
    private void GoBack() => _navigateBack();

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    [RelayCommand(CanExecute = nameof(CanReadOnline))]
    private void ReadOnline()
    {
        if (Artwork is not null)
        {
            _readOnline(Artwork);
        }
    }

    private bool CanReadOnline() => Artwork is not null;

    [RelayCommand(CanExecute = nameof(CanReadOnline))]
    private Task DownloadArtworkAsync()
    {
        if (Artwork is null || _syncBus.DownloadBridge is not { } bridge)
        {
            return Task.CompletedTask;
        }

        return bridge.EnqueuePixivArtworkAsync(
            Artwork,
            Artwork.Id,
            Artwork.Title,
            Artwork.Artist?.Name,
            Artwork.PageCount);
    }

    [RelayCommand(CanExecute = nameof(CanOpenArtist))]
    private void OpenArtistProfile()
    {
        if (Artwork is not null && Artwork.Artist.Id > 0)
        {
            _openArtistProfile(Artwork.Artist.Id, Artwork.Artist);
        }
    }

    private bool CanOpenArtist() => Artwork is not null && Artwork.Artist.Id > 0;

    [RelayCommand]
    private async Task ToggleSaveArtworkAsync()
    {
        if (Artwork is null)
        {
            return;
        }

        if (IsArtworkSaved)
        {
            await _storage.RemoveSavedArtworkAsync(Artwork.Id).ConfigureAwait(true);
            IsArtworkSaved = false;
        }
        else
        {
            await _storage.SaveArtworkAsync(new PixivSavedArtworkRecord(
                Artwork.Id,
                Artwork.Title,
                Artwork.Artist.Id,
                Artwork.Artist.Name,
                Artwork.ThumbnailUrl,
                Artwork.PageCount,
                Artwork.XRestrict,
                DateTimeOffset.UtcNow)).ConfigureAwait(true);
            IsArtworkSaved = true;
        }

        _syncBus.NotifySavedArtworksChanged();
    }

    [RelayCommand]
    private async Task ToggleSaveArtistAsync()
    {
        if (Artwork is null || Artwork.Artist.Id <= 0)
        {
            return;
        }

        if (IsArtistSaved)
        {
            await _storage.RemoveSavedArtistAsync(Artwork.Artist.Id).ConfigureAwait(true);
            IsArtistSaved = false;
        }
        else
        {
            await _storage.SaveArtistAsync(new PixivSavedArtistRecord(
                Artwork.Artist.Id,
                Artwork.Artist.Name,
                Artwork.Artist.Account,
                Artwork.Artist.AvatarUrl,
                DateTimeOffset.UtcNow)).ConfigureAwait(true);
            IsArtistSaved = true;
        }

        _syncBus.NotifySavedArtistsChanged();
    }

    [RelayCommand]
    private async Task RetryRelatedArtworksAsync()
    {
        if (_disposed || IsLoadingRelated || Artwork is null)
        {
            return;
        }

        CancellationToken ct = _loadCts?.Token ?? CancellationToken.None;
        await LoadRelatedArtworksAsync(Artwork.Id, ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LoadMoreRelatedAsync()
    {
        if (_disposed || IsLoadingRelated || IsLoadingMoreRelated || !CanLoadMoreRelated || string.IsNullOrWhiteSpace(_relatedNextUrl))
        {
            return;
        }

        IsLoadingMoreRelated = true;
        try
        {
            PixivArtworkPageResult page = await _apiClient
                .GetRelatedArtworksAsync(_artworkId, _relatedNextUrl)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existing = RelatedArtworks.Select(static a => a.ArtworkId).ToHashSet();

            foreach (PixivArtwork related in page.Artworks)
            {
                if (related.Id != _artworkId && existing.Add(related.Id))
                {
                    RelatedArtworks.Add(new PixivArtworkCardViewModel(
                        related,
                        savedIds.Contains(related.Id),
                        _imageLoader,
                        _openRelatedArtwork,
                        ToggleRelatedSaveAsync,
                        readArtwork: (art, _) =>
                        {
                            if (art is not null)
                            {
                                _readOnline(art);
                            }
                        },
                        downloadBridge: _syncBus.DownloadBridge));
                }
            }

            _relatedNextUrl = page.NextUrl;
            CanLoadMoreRelated = !string.IsNullOrWhiteSpace(_relatedNextUrl);
            OnPropertyChanged(nameof(HasRelatedArtworks));
        }
        catch
        {
            // Keep existing related artworks intact.
        }
        finally
        {
            IsLoadingMoreRelated = false;
        }
    }

    private async Task LoadAsync()
    {
        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = Artwork is null;
        ErrorMessage = null;
        RequiresAuth = false;

        try
        {
            if (Artwork is null)
            {
                PixivArtwork fetched = await _apiClient.GetArtworkDetailAsync(_artworkId, ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                Artwork = fetched;
            }

            IsLoading = false;
            PixivArtwork current = Artwork;

            // Load cover + adaptive dominant color, avatar, saved states, tags, and related artworks in parallel.
            Task coverTask = LoadCoverAndTintAsync(current, ct);
            Task avatarTask = LoadAvatarAsync(current.Artist.AvatarUrl, ct);
            Task statesTask = LoadSavedAndTagStatesAsync(current, ct);
            Task relatedTask = LoadRelatedArtworksAsync(current.Id, ct);

            await Task.WhenAll(coverTask, avatarTask, statesTask, relatedTask).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (PixivApiException ex)
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                RequiresAuth = ex.IsAuthenticationRequired;
                ErrorMessage = ex.IsAuthenticationRequired ? null : ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivArtworkDetailViewModel.LoadAsync", ex, $"ArtworkId={_artworkId}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                ErrorMessage = $"Could not load artwork: {ex.Message}";
            }
        }
    }

    private async Task LoadCoverAndTintAsync(PixivArtwork artwork, CancellationToken ct)
    {
        string coverUrl = artwork.Pages.Count > 0
            ? artwork.Pages[0].ResolveUrl(PixivReadingQuality.Good, artwork.IsUgoira)
            : artwork.ThumbnailUrl;

        if (string.IsNullOrWhiteSpace(coverUrl))
        {
            return;
        }

        (Bitmap? bmp, string? dominantHex) = await _imageLoader
            .LoadWithDominantColorAsync(coverUrl, ct)
            .ConfigureAwait(true);

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        CoverBitmap = bmp;
        DominantColorHex = dominantHex;
        if (!string.IsNullOrWhiteSpace(dominantHex))
        {
            _themeService.SetDynamicOverride(dominantHex);
        }
    }

    private async Task LoadAvatarAsync(string? avatarUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            return;
        }

        Bitmap? avatar = await _imageLoader.LoadAsync(avatarUrl, ct).ConfigureAwait(true);
        if (!ct.IsCancellationRequested && !_disposed)
        {
            ArtistAvatarBitmap = avatar;
        }
    }

    private async Task LoadSavedAndTagStatesAsync(PixivArtwork artwork, CancellationToken ct)
    {
        IsArtworkSaved = await _storage.IsArtworkSavedAsync(artwork.Id, ct).ConfigureAwait(true);
        IsArtistSaved = artwork.Artist.Id > 0 && await _storage.IsArtistSavedAsync(artwork.Artist.Id, ct).ConfigureAwait(true);
        IReadOnlySet<string> favTags = await _storage.GetFavoriteTagNamesAsync(ct).ConfigureAwait(true);

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        Tags.Clear();
        foreach (PixivTag tag in artwork.Tags)
        {
            PixivTag captured = tag;
            Tags.Add(new PixivDetailTagChipViewModel(
                captured,
                favTags.Contains(captured.Name),
                new RelayCommand(() => _searchByTag(captured.Name)),
                new AsyncRelayCommand(() => ToggleTagFavoriteAsync(captured))));
        }

        OnPropertyChanged(nameof(HasTags));
    }

    private async Task LoadRelatedArtworksAsync(long artworkId, CancellationToken ct)
    {
        IsLoadingRelated = true;
        RelatedErrorMessage = null;
        try
        {
            PixivArtworkPageResult page = await _apiClient.GetRelatedArtworksAsync(artworkId, cancellationToken: ct).ConfigureAwait(true);
            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            RelatedArtworks.Clear();
            foreach (PixivArtwork related in page.Artworks)
            {
                if (related.Id != artworkId)
                {
                    RelatedArtworks.Add(new PixivArtworkCardViewModel(
                        related,
                        savedIds.Contains(related.Id),
                        _imageLoader,
                        _openRelatedArtwork,
                        ToggleRelatedSaveAsync,
                        readArtwork: (art, _) =>
                        {
                            if (art is not null)
                            {
                                _readOnline(art);
                            }
                        },
                        downloadBridge: _syncBus.DownloadBridge));
                }
            }

            _relatedNextUrl = page.NextUrl;
            CanLoadMoreRelated = !string.IsNullOrWhiteSpace(_relatedNextUrl);
            OnPropertyChanged(nameof(HasRelatedArtworks));
            OnPropertyChanged(nameof(ShowEmptyRelated));
        }
        catch (OperationCanceledException)
        {
        }
        catch (PixivApiException ex)
        {
            CrashLogger.LogException("PixivArtworkDetailViewModel.LoadRelatedArtworksAsync", ex, $"ArtworkId={artworkId}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                RelatedErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivArtworkDetailViewModel.LoadRelatedArtworksAsync", ex, $"ArtworkId={artworkId}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                RelatedErrorMessage = "Could not load related artworks.";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingRelated = false;
                OnPropertyChanged(nameof(HasRelatedArtworks));
                OnPropertyChanged(nameof(ShowEmptyRelated));
            }
        }
    }

    private async Task ToggleTagFavoriteAsync(PixivTag tag)
    {
        PixivDetailTagChipViewModel? chip = Tags.FirstOrDefault(t => string.Equals(t.Name, tag.Name, StringComparison.OrdinalIgnoreCase));
        bool currentlyFav = chip?.IsFavorited ?? await _storage.IsTagFavoritedAsync(tag.Name).ConfigureAwait(true);

        if (currentlyFav)
        {
            await _storage.RemoveFavoriteTagAsync(tag.Name).ConfigureAwait(true);
            if (chip is not null)
            {
                chip.IsFavorited = false;
            }
        }
        else
        {
            await _storage.AddFavoriteTagAsync(new PixivFavoriteTagRecord(tag.Name, tag.TranslatedName, DateTimeOffset.UtcNow)).ConfigureAwait(true);
            if (chip is not null)
            {
                chip.IsFavorited = true;
            }
        }

        _syncBus.NotifyFavoriteTagsChanged();
    }

    private async Task ToggleRelatedSaveAsync(PixivArtworkCardViewModel card)
    {
        if (card.IsSaved)
        {
            await _storage.RemoveSavedArtworkAsync(card.ArtworkId).ConfigureAwait(true);
            card.IsSaved = false;
        }
        else
        {
            await _storage.SaveArtworkAsync(card.ToSavedRecord()).ConfigureAwait(true);
            card.IsSaved = true;
        }

        _syncBus.NotifySavedArtworksChanged();
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _syncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            DownloadStatus = bridge.GetArtworkDownloadStatus(Artwork?.Id ?? _artworkId);
            foreach (PixivArtworkCardViewModel card in RelatedArtworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _ = RefreshSavedArtworkFlagsAsync());

    private async Task RefreshSavedArtworkFlagsAsync()
    {
        if (_disposed || Artwork is null)
        {
            return;
        }

        IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
        IsArtworkSaved = savedIds.Contains(Artwork.Id);
        foreach (PixivArtworkCardViewModel card in RelatedArtworks)
        {
            card.IsSaved = savedIds.Contains(card.ArtworkId);
        }
    }

    private void OnSavedArtistsChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _ = RefreshSavedArtistFlagAsync());

    private async Task RefreshSavedArtistFlagAsync()
    {
        if (_disposed || Artwork is null || Artwork.Artist.Id <= 0)
        {
            return;
        }

        IsArtistSaved = await _storage.IsArtistSavedAsync(Artwork.Artist.Id).ConfigureAwait(true);
    }

    private void OnFavoriteTagsChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => _ = RefreshFavoriteTagFlagsAsync());

    private async Task RefreshFavoriteTagFlagsAsync()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlySet<string> favs = await _storage.GetFavoriteTagNamesAsync().ConfigureAwait(true);
        foreach (PixivDetailTagChipViewModel chip in Tags)
        {
            chip.IsFavorited = favs.Contains(chip.Name);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _syncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged -= OnSavedArtistsChanged;
        _syncBus.FavoriteTagsChanged -= OnFavoriteTagsChanged;
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
