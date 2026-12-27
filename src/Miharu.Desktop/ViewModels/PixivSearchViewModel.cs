using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Card ViewModel for an artist returned by Pixiv artist search.
/// </summary>
public sealed partial class PixivArtistCardViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly Action<long, PixivArtistSummary?> _openArtist;
    private readonly Func<PixivArtistCardViewModel, Task> _toggleSave;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private bool _isSaved;

    public PixivArtistCardViewModel(
        PixivArtistSummary artist,
        bool isSaved,
        PixivRemoteImageLoader imageLoader,
        Action<long, PixivArtistSummary?> openArtist,
        Func<PixivArtistCardViewModel, Task> toggleSave)
    {
        Artist = artist;
        _isSaved = isSaved;
        _imageLoader = imageLoader;
        _openArtist = openArtist;
        _toggleSave = toggleSave;

        if (!string.IsNullOrWhiteSpace(artist.AvatarUrl))
        {
            _ = LoadAvatarAsync(artist.AvatarUrl);
        }
    }

    public PixivArtistSummary Artist { get; }
    public long ArtistId => Artist.Id;
    public string Name => Artist.Name;
    public string AccountHandle => string.IsNullOrWhiteSpace(Artist.Account) ? string.Empty : $"@{Artist.Account}";
    public bool HasAvatar => AvatarBitmap is not null;
    public string SaveLabel => IsSaved ? "Saved" : "Save Artist";

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnIsSavedChanged(bool value) => OnPropertyChanged(nameof(SaveLabel));

    [RelayCommand]
    private void Open() => _openArtist(Artist.Id, Artist);

    [RelayCommand]
    private Task ToggleSaveAsync() => _toggleSave(this);

    private async Task LoadAvatarAsync(string url)
    {
        Bitmap? bmp = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => AvatarBitmap = bmp);
        }
    }
}

/// <summary>
/// ViewModel displaying Pixiv online search results (Tags, Title, or Artist scope) triggered from the Top Card.
/// </summary>
public sealed partial class PixivSearchViewModel : SectionViewModelBase, IDisposable
{
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly IPixivStorageRepository _storage;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<long, PixivArtistSummary?> _openArtist;
    private readonly Action _openPixivSettings;

    private CancellationTokenSource? _loadCts;
    private string? _nextUrl;
    private bool _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _activeQuery = string.Empty;

    [ObservableProperty]
    private PixivSearchScope _activeScope = PixivSearchScope.Tags;

    [ObservableProperty]
    private PixivAgeFilter _selectedAgeFilter = PixivAgeFilter.AllAge;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _canLoadMore;

    public PixivSearchViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<long, PixivArtistSummary?> openArtist,
        Action openPixivSettings)
        : base(NavSection.PixivSearch, "Pixiv Search", "Online Pixiv search results.")
    {
        _apiClient = apiClient;
        _authService = authService;
        _storage = storage;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _openArtist = openArtist;
        _openPixivSettings = openPixivSettings;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged += OnSavedArtistsChanged;
    }

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];
    public ObservableCollection<PixivArtistCardViewModel> Artists { get; } = [];

    public bool IsArtistSearch => ActiveScope == PixivSearchScope.Artist;
    public bool IsArtworkSearch => !IsArtistSearch;
    public bool IsAllAgeSelected => SelectedAgeFilter == PixivAgeFilter.AllAge;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool HasArtworks => Artworks.Count > 0;
    public bool HasArtists => Artists.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && (IsArtistSearch ? !HasArtists : !HasArtworks);

    public string HeaderTitle => string.IsNullOrWhiteSpace(ActiveQuery)
        ? "Pixiv Search"
        : $"Search: {ActiveQuery}";

    public string ScopeBadgeLabel => ActiveScope switch
    {
        PixivSearchScope.Title => "Title",
        PixivSearchScope.Artist => "Artist",
        _ => "Tags"
    };

    partial void OnActiveQueryChanged(string value) => OnPropertyChanged(nameof(HeaderTitle));

    partial void OnActiveScopeChanged(PixivSearchScope value)
    {
        OnPropertyChanged(nameof(IsArtistSearch));
        OnPropertyChanged(nameof(IsArtworkSearch));
        OnPropertyChanged(nameof(ScopeBadgeLabel));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter value)
    {
        OnPropertyChanged(nameof(IsAllAgeSelected));
        OnPropertyChanged(nameof(IsR18Selected));

        if (!string.IsNullOrWhiteSpace(ActiveQuery) && IsArtworkSearch)
        {
            _ = ExecuteSearchAsync(ActiveQuery, ActiveScope);
        }
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnRequiresAuthChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    [RelayCommand]
    private void SelectAllAge() => SelectedAgeFilter = PixivAgeFilter.AllAge;

    [RelayCommand]
    private void SelectR18() => SelectedAgeFilter = PixivAgeFilter.R18;

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    public async Task ExecuteSearchAsync(string query, PixivSearchScope scope)
    {
        if (_disposed)
        {
            return;
        }

        string trimmed = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        ActiveQuery = trimmed;
        ActiveScope = scope;

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;
        _nextUrl = null;
        CanLoadMore = false;
        Artworks.Clear();
        Artists.Clear();
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(HasArtists));

        if (!_authService.HasRefreshToken)
        {
            RequiresAuth = true;
            IsLoading = false;
            return;
        }

        try
        {
            if (scope == PixivSearchScope.Artist)
            {
                PixivArtistSearchResult result = await _apiClient.SearchArtistsAsync(trimmed, cancellationToken: ct).ConfigureAwait(true);
                IReadOnlySet<long> savedArtistIds = await _storage.GetSavedArtistIdsAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                foreach (PixivArtistSummary artist in result.Artists)
                {
                    Artists.Add(new PixivArtistCardViewModel(
                        artist,
                        savedArtistIds.Contains(artist.Id),
                        _imageLoader,
                        _openArtist,
                        ToggleArtistSaveAsync));
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
                OnPropertyChanged(nameof(HasArtists));
            }
            else
            {
                PixivArtworkPageResult result = await _apiClient
                    .SearchArtworksAsync(trimmed, scope, SelectedAgeFilter, cancellationToken: ct)
                    .ConfigureAwait(true);

                IReadOnlySet<long> savedArtworkIds = await _storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                foreach (PixivArtwork artwork in result.Artworks)
                {
                    Artworks.Add(new PixivArtworkCardViewModel(
                        artwork,
                        savedArtworkIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync));
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
                OnPropertyChanged(nameof(HasArtworks));
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
        catch (PixivApiException ex)
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                RequiresAuth = ex.IsAuthenticationRequired;
                ErrorMessage = ex.IsAuthenticationRequired ? null : ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.ExecuteSearchAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Search failed: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (_disposed || IsLoading || IsLoadingMore || !CanLoadMore || string.IsNullOrWhiteSpace(_nextUrl))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            if (ActiveScope == PixivSearchScope.Artist)
            {
                PixivArtistSearchResult result = await _apiClient.SearchArtistsAsync(ActiveQuery, _nextUrl).ConfigureAwait(true);
                IReadOnlySet<long> savedArtistIds = await _storage.GetSavedArtistIdsAsync().ConfigureAwait(true);
                var existing = Artists.Select(static a => a.ArtistId).ToHashSet();

                foreach (PixivArtistSummary artist in result.Artists)
                {
                    if (existing.Add(artist.Id))
                    {
                        Artists.Add(new PixivArtistCardViewModel(
                            artist,
                            savedArtistIds.Contains(artist.Id),
                            _imageLoader,
                            _openArtist,
                            ToggleArtistSaveAsync));
                    }
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
                OnPropertyChanged(nameof(HasArtists));
            }
            else
            {
                PixivArtworkPageResult result = await _apiClient
                    .SearchArtworksAsync(ActiveQuery, ActiveScope, SelectedAgeFilter, _nextUrl)
                    .ConfigureAwait(true);

                IReadOnlySet<long> savedArtworkIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
                var existing = Artworks.Select(static a => a.ArtworkId).ToHashSet();

                foreach (PixivArtwork artwork in result.Artworks)
                {
                    if (existing.Add(artwork.Id))
                    {
                        Artworks.Add(new PixivArtworkCardViewModel(
                            artwork,
                            savedArtworkIds.Contains(artwork.Id),
                            _imageLoader,
                            _openArtwork,
                            ToggleArtworkSaveAsync));
                    }
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
                OnPropertyChanged(nameof(HasArtworks));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private async Task ToggleArtworkSaveAsync(PixivArtworkCardViewModel card)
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

    private async Task ToggleArtistSaveAsync(PixivArtistCardViewModel card)
    {
        if (card.IsSaved)
        {
            await _storage.RemoveSavedArtistAsync(card.ArtistId).ConfigureAwait(true);
            card.IsSaved = false;
        }
        else
        {
            await _storage.SaveArtistAsync(new PixivSavedArtistRecord(
                card.Artist.Id,
                card.Artist.Name,
                card.Artist.Account,
                card.Artist.AvatarUrl,
                DateTimeOffset.UtcNow)).ConfigureAwait(true);
            card.IsSaved = true;
        }

        _syncBus.NotifySavedArtistsChanged();
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e)
    {
        if (Artworks.Count > 0)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtworksAsync());
        }
    }

    private async Task SyncSavedArtworksAsync()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
        foreach (PixivArtworkCardViewModel card in Artworks)
        {
            card.IsSaved = savedIds.Contains(card.ArtworkId);
        }
    }

    private void OnSavedArtistsChanged(object? sender, EventArgs e)
    {
        if (Artists.Count > 0)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtistsAsync());
        }
    }

    private async Task SyncSavedArtistsAsync()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlySet<long> savedIds = await _storage.GetSavedArtistIdsAsync().ConfigureAwait(true);
        foreach (PixivArtistCardViewModel card in Artists)
        {
            card.IsSaved = savedIds.Contains(card.ArtistId);
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _syncBus.SavedArtworksChanged -= OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged -= OnSavedArtistsChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
