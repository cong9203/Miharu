using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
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
/// ViewModel displaying Pixiv online search results (Tags, Title, or Artist scope) triggered from the Top Card,
/// with dynamic client-side filter/sort and Large/Small/List view modes for artwork results.
/// </summary>
public sealed partial class PixivSearchViewModel : SectionViewModelBase, IPixivBrowseToolbarTarget, IDisposable
{
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly IPixivStorageRepository _storage;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long> _readArtwork;
    private readonly Action<long, PixivArtistSummary?> _openArtist;
    private readonly Action _openPixivSettings;
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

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
    private PixivAgeFilter? _selectedAgeFilter;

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

    [ObservableProperty]
    private PixivFilterCriteria _activeToolbarFilter = PixivFilterCriteria.Empty;

    [ObservableProperty]
    private PixivSortField _activeSortField = PixivSortField.Default;

    [ObservableProperty]
    private SortDirection _activeSortDirection = SortDirection.Ascending;

    [ObservableProperty]
    private BrowseViewMode _currentViewMode = BrowseViewMode.Large;

    public PixivSearchViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action<long, PixivArtistSummary?> openArtist,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(NavSection.Pixiv, "Pixiv Search", "Online Pixiv search results.")
    {
        _apiClient = apiClient;
        _authService = authService;
        _storage = storage;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _openArtist = openArtist;
        _openPixivSettings = openPixivSettings;
        _currentViewMode = initialViewMode;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged += OnSavedArtistsChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterOptionsChanged;
    public event EventHandler? ToolbarFiltersChanged;

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];
    public ObservableCollection<PixivArtistCardViewModel> Artists { get; } = [];

    public bool IsArtistSearch => ActiveScope == PixivSearchScope.Artist;
    public bool IsArtworkSearch => !IsArtistSearch;
    public bool IsAllSelected => SelectedAgeFilter is null;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;
    public string SelectedRatingLabel => SelectedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All";

    public void SetRatingFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        PixivAgeFilter? next = string.Equals(label, "R-18", StringComparison.OrdinalIgnoreCase)
            ? PixivAgeFilter.R18
            : null;
        if (SelectedAgeFilter != next)
        {
            SelectedAgeFilter = next;
        }
    }

    public bool HasArtworks => Artworks.Count > 0;
    public bool HasArtists => Artists.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;
    public bool ShowFilteredEmptyState => IsArtworkSearch && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && (IsArtistSearch ? !HasArtists : _rawArtworks.Count == 0);

    public event EventHandler? ExitSearchRequested;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;
    public bool ShowGridSkeleton => IsLoading && !HasArtworks && !HasArtists && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && !HasArtists && IsListView;

    [RelayCommand]
    private void ExitSearch() => ExitSearchRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    public Task RefreshAsync() => string.IsNullOrWhiteSpace(ActiveQuery)
        ? Task.CompletedTask
        : ExecuteSearchAsync(ActiveQuery, ActiveScope);

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;
    public bool IsListView => CurrentViewMode == BrowseViewMode.List;
    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;
    public bool IsArtworkGridVisible => IsArtworkSearch && IsGridView;
    public bool IsArtworkListVisible => IsArtworkSearch && IsListView;
    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);
    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);
    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    public string HeaderTitle => string.IsNullOrWhiteSpace(ActiveQuery)
        ? "Pixiv Search"
        : $"Search results for '{ActiveQuery}'";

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
        OnPropertyChanged(nameof(IsArtworkGridVisible));
        OnPropertyChanged(nameof(IsArtworkListVisible));
        OnPropertyChanged(nameof(ScopeBadgeLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);
        NotifyVisibilityProperties();
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (!string.IsNullOrWhiteSpace(ActiveQuery) && IsArtworkSearch)
        {
            _ = ExecuteSearchAsync(ActiveQuery, ActiveScope);
        }
    }

    partial void OnIsLoadingChanged(bool value) => NotifyVisibilityProperties();
    partial void OnRequiresAuthChanged(bool value) => NotifyVisibilityProperties();
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        NotifyVisibilityProperties();
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        bool small = value == BrowseViewMode.Small;
        foreach (PixivArtworkCardViewModel card in _rawArtworks)
        {
            card.IsSmallView = small;
        }

        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallView));
        OnPropertyChanged(nameof(IsArtworkGridVisible));
        OnPropertyChanged(nameof(IsArtworkListVisible));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
    }

    public IReadOnlyList<string> GetFilterAuthorOptions() =>
        IsArtworkSearch ? PixivBrowseCollectionHelper.ExtractAuthorOptions(_rawArtworks) : [];

    public IReadOnlyList<string> GetFilterTagOptions() =>
        IsArtworkSearch ? PixivBrowseCollectionHelper.ExtractTagOptions(_rawArtworks) : [];

    public void ApplyToolbarFilter(PixivFilterCriteria criteria)
    {
        ActiveToolbarFilter = criteria ?? PixivFilterCriteria.Empty;
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        ReprojectArtworks();
    }

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = PixivFilterCriteria.Empty;
            OnPropertyChanged(nameof(HasActiveToolbarFilter));
            ReprojectArtworks();
        }
    }

    public void SetSort(PixivSortField field, SortDirection direction)
    {
        if (ActiveSortField == field && ActiveSortDirection == direction)
        {
            return;
        }

        ActiveSortField = field;
        ActiveSortDirection = direction;
        ReprojectArtworks();
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
        }
    }

    [RelayCommand]
    private void SelectAll() => SelectedAgeFilter = null;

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
        _rawArtworks.Clear();
        Artworks.Clear();
        Artists.Clear();
        NotifyVisibilityProperties();

        if (!_authService.HasRefreshToken)
        {
            RequiresAuth = true;
            IsLoading = false;
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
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
                NotifyVisibilityProperties();
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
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

                int orderIndex = 0;
                bool isSmall = IsSmallView;
                foreach (PixivArtwork artwork in result.Artworks)
                {
                    _rawArtworks.Add(new PixivArtworkCardViewModel(
                        artwork,
                        savedArtworkIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync,
                        readArtwork: _readArtwork,
                        originalOrderIndex: orderIndex++,
                        isSmallView: isSmall,
                        downloadBridge: _syncBus.DownloadBridge));
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
                ReprojectArtworks();
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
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
                NotifyVisibilityProperties();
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
                NotifyVisibilityProperties();
            }
            else
            {
                PixivArtworkPageResult result = await _apiClient
                    .SearchArtworksAsync(ActiveQuery, ActiveScope, SelectedAgeFilter, _nextUrl)
                    .ConfigureAwait(true);

                IReadOnlySet<long> savedArtworkIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
                var existing = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
                int nextIndex = _rawArtworks.Count;
                bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);
                bool isSmall = IsSmallView;

                foreach (PixivArtwork artwork in result.Artworks)
                {
                    if (existing.Add(artwork.Id))
                    {
                        var card = new PixivArtworkCardViewModel(
                            artwork,
                            savedArtworkIds.Contains(artwork.Id),
                            _imageLoader,
                            _openArtwork,
                            ToggleArtworkSaveAsync,
                            readArtwork: _readArtwork,
                            originalOrderIndex: nextIndex++,
                            isSmallView: isSmall,
                            downloadBridge: _syncBus.DownloadBridge);
                        _rawArtworks.Add(card);
                        if (directAppend)
                        {
                            Artworks.Add(card);
                        }
                    }
                }

                _nextUrl = result.NextUrl;
                CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);

                if (!directAppend)
                {
                    ReprojectArtworks();
                }
                else
                {
                    NotifyVisibilityProperties();
                }

                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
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

    private void ReprojectArtworks()
    {
        PixivBrowseCollectionHelper.Project(
            _rawArtworks,
            Artworks,
            ActiveToolbarFilter,
            ActiveSortField,
            ActiveSortDirection,
            IsSmallView);
        NotifyVisibilityProperties();
    }

    private void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(HasArtists));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    private async Task ToggleArtworkSaveAsync(PixivArtworkCardViewModel card)
    {
        try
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
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.ToggleArtworkSaveAsync", ex, $"ArtworkId={card.ArtworkId}");
        }
    }

    private async Task ToggleArtistSaveAsync(PixivArtistCardViewModel card)
    {
        try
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
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivSearchViewModel.ToggleArtistSaveAsync", ex, $"ArtistId={card.ArtistId}");
        }
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _syncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in _rawArtworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e)
    {
        if (_rawArtworks.Count > 0)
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
        foreach (PixivArtworkCardViewModel card in _rawArtworks)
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
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
