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
/// Selectable chip representing either "All Saved Artists" or an individual app-local Saved Pixiv Artist.
/// </summary>
public sealed partial class PixivSavedArtistChipViewModel : ObservableObject
{
    private readonly PixivRemoteImageLoader? _imageLoader;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    public PixivSavedArtistChipViewModel(
        bool isAllArtists,
        long artistId,
        string name,
        string account,
        string? avatarUrl,
        PixivRemoteImageLoader? imageLoader,
        IRelayCommand selectCommand,
        IRelayCommand? removeCommand = null,
        IRelayCommand? openProfileCommand = null)
    {
        IsAllArtists = isAllArtists;
        ArtistId = artistId;
        Name = name;
        Account = account;
        AvatarUrl = avatarUrl;
        _imageLoader = imageLoader;
        SelectCommand = selectCommand;
        RemoveCommand = removeCommand;
        OpenProfileCommand = openProfileCommand;

        if (!isAllArtists && !string.IsNullOrWhiteSpace(avatarUrl) && imageLoader is not null)
        {
            _ = LoadAvatarAsync(avatarUrl);
        }
    }

    public bool IsAllArtists { get; }
    public bool IsIndividualArtist => !IsAllArtists;
    public long ArtistId { get; }
    public string Name { get; }
    public string Account { get; }
    public string? AvatarUrl { get; }
    public bool HasAvatar => AvatarBitmap is not null;

    public IRelayCommand SelectCommand { get; }
    public IRelayCommand? RemoveCommand { get; }
    public IRelayCommand? OpenProfileCommand { get; }

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));

    private async Task LoadAvatarAsync(string url)
    {
        if (_imageLoader is null)
        {
            return;
        }

        Bitmap? bmp = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => AvatarBitmap = bmp);
        }
    }
}

/// <summary>
/// ViewModel for Pixiv -> Saved (strictly app-local SQLite Saved Artworks &amp; Saved Artists, online browsing).
/// Supports toggling between Saved Artworks and Saved Artists with unified toolbar filter, sort, and view modes.
/// </summary>
public sealed partial class PixivSavedViewModel : SectionViewModelBase, IPixivBrowseToolbarTarget, IDisposable
{
    private const int MaxArtistFeedFanOutConcurrency = 3;

    private readonly IPixivStorageRepository _storage;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long> _readArtwork;
    private readonly Action<long, PixivArtistSummary?> _openArtistProfile;
    private readonly Action _openPixivSettings;
    private readonly List<PixivArtworkCardViewModel> _rawSavedArtworks = [];
    private readonly List<PixivArtworkCardViewModel> _rawArtistFeedArtworks = [];

    private CancellationTokenSource? _loadCts;
    private string? _singleArtistNextUrl;
    private bool _hasActivated;
    private bool _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isShowingArtistsMode;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _requiresAuth;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private long? _selectedArtistId;

    [ObservableProperty]
    private string _selectedArtistName = "All Saved Artists";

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

    public PixivSavedViewModel(
        IPixivStorageRepository storage,
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action<long, PixivArtistSummary?> openArtistProfile,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(NavSection.Pixiv, "Saved", "App-local saved Pixiv artworks and artists.")
    {
        _storage = storage;
        _apiClient = apiClient;
        _authService = authService;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _openArtistProfile = openArtistProfile;
        _openPixivSettings = openPixivSettings;
        _currentViewMode = initialViewMode;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.SavedArtistsChanged += OnSavedArtistsChanged;
        _syncBus.AuthStateChanged += OnAuthStateChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterOptionsChanged;

    public ObservableCollection<PixivArtworkCardViewModel> SavedArtworks { get; } = [];
    public ObservableCollection<PixivSavedArtistChipViewModel> ArtistChips { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> ArtistFeedArtworks { get; } = [];

    public bool IsShowingArtworksMode => !IsShowingArtistsMode;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;
    public bool HasSavedArtworks => SavedArtworks.Count > 0;
    public bool HasSavedArtists => ArtistChips.Count > 1;
    public bool HasArtistFeedArtworks => ArtistFeedArtworks.Count > 0;
    public bool IsIndividualArtistSelected => SelectedArtistId.HasValue;

    public bool ShowEmptySavedArtworks => IsShowingArtworksMode && !IsLoading && _rawSavedArtworks.Count == 0;
    public bool ShowFilteredEmptySavedArtworks => IsShowingArtworksMode && !IsLoading && _rawSavedArtworks.Count > 0 && !HasSavedArtworks && HasActiveToolbarFilter;
    public bool ShowEmptySavedArtists => IsShowingArtistsMode && !IsLoading && !HasSavedArtists;
    public bool ShowArtistFeedAuthPrompt => IsShowingArtistsMode && HasSavedArtists && RequiresAuth && !IsLoading;
    public bool ShowArtistFeedEmpty => IsShowingArtistsMode && HasSavedArtists && !RequiresAuth && !IsLoading && !HasError && _rawArtistFeedArtworks.Count == 0;
    public bool ShowFilteredEmptyArtistFeed => IsShowingArtistsMode && HasSavedArtists && !RequiresAuth && !IsLoading && !HasError && _rawArtistFeedArtworks.Count > 0 && !HasArtistFeedArtworks && HasActiveToolbarFilter;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;
    public bool ShowSavedGridSkeleton => IsShowingArtworksMode && IsLoading && !HasSavedArtworks && IsGridView;
    public bool ShowSavedListSkeleton => IsShowingArtworksMode && IsLoading && !HasSavedArtworks && IsListView;
    public bool ShowArtistFeedGridSkeleton => IsShowingArtistsMode && IsLoading && !HasArtistFeedArtworks && IsGridView;
    public bool ShowArtistFeedListSkeleton => IsShowingArtistsMode && IsLoading && !HasArtistFeedArtworks && IsListView;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;
    public bool IsListView => CurrentViewMode == BrowseViewMode.List;
    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);
    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);
    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    public string ItemCountLabel => IsShowingArtworksMode
        ? (HasActiveToolbarFilter
            ? $"{SavedArtworks.Count} of {_rawSavedArtworks.Count} saved artworks"
            : (SavedArtworks.Count == 1 ? "1 saved artwork" : $"{SavedArtworks.Count} saved artworks"))
        : (Math.Max(0, ArtistChips.Count - 1) == 1 ? "1 saved artist" : $"{Math.Max(0, ArtistChips.Count - 1)} saved artists");

    partial void OnIsShowingArtistsModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsShowingArtworksMode));
        OnPropertyChanged(nameof(ItemCountLabel));
        NotifyVisibilityStates();
        _ = RefreshAsync();
    }

    partial void OnIsLoadingChanged(bool value) => NotifyVisibilityStates();
    partial void OnRequiresAuthChanged(bool value) => NotifyVisibilityStates();
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        NotifyVisibilityStates();
    }

    partial void OnSelectedArtistIdChanged(long? value) => OnPropertyChanged(nameof(IsIndividualArtistSelected));

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        bool small = value == BrowseViewMode.Small;
        foreach (PixivArtworkCardViewModel card in _rawSavedArtworks)
        {
            card.IsSmallView = small;
        }

        foreach (PixivArtworkCardViewModel card in _rawArtistFeedArtworks)
        {
            card.IsSmallView = small;
        }

        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallView));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
        NotifyVisibilityStates();
    }

    public void OnActivated()
    {
        if (!_hasActivated)
        {
            _hasActivated = true;
            _ = RefreshAsync();
        }
    }

    public IReadOnlyList<string> GetFilterAuthorOptions() =>
        PixivBrowseCollectionHelper.ExtractAuthorOptions(IsShowingArtworksMode ? _rawSavedArtworks : _rawArtistFeedArtworks);

    public IReadOnlyList<string> GetFilterTagOptions() =>
        PixivBrowseCollectionHelper.ExtractTagOptions(IsShowingArtworksMode ? _rawSavedArtworks : _rawArtistFeedArtworks);

    public void ApplyToolbarFilter(PixivFilterCriteria criteria)
    {
        ActiveToolbarFilter = criteria ?? PixivFilterCriteria.Empty;
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        ReprojectActiveList();
    }

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = PixivFilterCriteria.Empty;
            OnPropertyChanged(nameof(HasActiveToolbarFilter));
            ReprojectActiveList();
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
        ReprojectActiveList();
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
        }
    }

    [RelayCommand]
    private void ShowArtworks() => IsShowingArtistsMode = false;

    [RelayCommand]
    private void ShowArtists() => IsShowingArtistsMode = true;

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

    [RelayCommand]
    private void OpenSelectedArtistProfile()
    {
        if (SelectedArtistId is { } id)
        {
            PixivSavedArtistChipViewModel? chip = ArtistChips.FirstOrDefault(c => c.ArtistId == id);
            PixivArtistSummary? summary = chip is null
                ? null
                : new PixivArtistSummary(chip.ArtistId, chip.Name, chip.Account, chip.AvatarUrl);
            _openArtistProfile(id, summary);
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _loadCts, nextCts);
        prev?.Cancel();
        prev?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        ErrorMessage = null;
        RequiresAuth = false;
        CanLoadMore = false;
        _singleArtistNextUrl = null;

        try
        {
            if (IsShowingArtworksMode)
            {
                IReadOnlyList<PixivSavedArtworkRecord> records = await _storage.GetSavedArtworksAsync(ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                _rawSavedArtworks.Clear();
                int orderIndex = 0;
                bool isSmall = IsSmallView;
                foreach (PixivSavedArtworkRecord record in records)
                {
                    _rawSavedArtworks.Add(new PixivArtworkCardViewModel(
                        record,
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync,
                        readArtwork: _readArtwork,
                        originalOrderIndex: orderIndex++,
                        isSmallView: isSmall,
                        downloadBridge: _syncBus.DownloadBridge));
                }

                ReprojectActiveList();
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                await LoadSavedArtistsAndFeedAsync(ct).ConfigureAwait(true);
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
            CrashLogger.LogException("PixivSavedViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load saved items: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                NotifyVisibilityStates();
            }
        }
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_disposed || IsLoading || IsLoadingMore || !CanLoadMore || SelectedArtistId is not { } artistId || string.IsNullOrWhiteSpace(_singleArtistNextUrl))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            PixivArtworkPageResult page = await _apiClient.GetArtistArtworksAsync(artistId, _singleArtistNextUrl).ConfigureAwait(true);
            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);

            var existingIds = _rawArtistFeedArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int nextIndex = _rawArtistFeedArtworks.Count;
            bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);
            bool isSmall = IsSmallView;

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    var card = new PixivArtworkCardViewModel(
                        artwork,
                        savedIds.Contains(artwork.Id),
                        _imageLoader,
                        _openArtwork,
                        ToggleArtworkSaveAsync,
                        readArtwork: _readArtwork,
                        originalOrderIndex: nextIndex++,
                        isSmallView: isSmall,
                        downloadBridge: _syncBus.DownloadBridge);
                    _rawArtistFeedArtworks.Add(card);
                    if (directAppend)
                    {
                        ArtistFeedArtworks.Add(card);
                    }
                }
            }

            _singleArtistNextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_singleArtistNextUrl);
            if (!directAppend)
            {
                ReprojectActiveList();
            }
            else
            {
                OnPropertyChanged(nameof(HasArtistFeedArtworks));
            }

            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingMore = false;
            NotifyVisibilityStates();
        }
    }

    private async Task LoadSavedArtistsAndFeedAsync(CancellationToken ct)
    {
        IReadOnlyList<PixivSavedArtistRecord> artists = await _storage.GetSavedArtistsAsync(ct).ConfigureAwait(true);
        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        if (SelectedArtistId.HasValue && artists.All(a => a.ArtistId != SelectedArtistId.Value))
        {
            SelectedArtistId = null;
            SelectedArtistName = "All Saved Artists";
        }

        ArtistChips.Clear();
        ArtistChips.Add(new PixivSavedArtistChipViewModel(
            isAllArtists: true,
            artistId: 0,
            name: "All Saved Artists",
            account: string.Empty,
            avatarUrl: null,
            imageLoader: null,
            selectCommand: new RelayCommand(() => SelectArtistFilter(null, "All Saved Artists")))
        {
            IsSelected = !SelectedArtistId.HasValue
        });

        foreach (PixivSavedArtistRecord artist in artists)
        {
            long id = artist.ArtistId;
            string name = artist.Name;
            string account = artist.Account;
            string? avatar = artist.AvatarUrl;

            ArtistChips.Add(new PixivSavedArtistChipViewModel(
                isAllArtists: false,
                artistId: id,
                name: name,
                account: account,
                avatarUrl: avatar,
                imageLoader: _imageLoader,
                selectCommand: new RelayCommand(() => SelectArtistFilter(id, name)),
                removeCommand: new AsyncRelayCommand(() => RemoveSavedArtistAsync(id)),
                openProfileCommand: new RelayCommand(() => _openArtistProfile(id, new PixivArtistSummary(id, name, account, avatar))))
            {
                IsSelected = SelectedArtistId == id
            });
        }

        OnPropertyChanged(nameof(HasSavedArtists));
        OnPropertyChanged(nameof(ItemCountLabel));

        _rawArtistFeedArtworks.Clear();
        ArtistFeedArtworks.Clear();
        OnPropertyChanged(nameof(HasArtistFeedArtworks));

        if (artists.Count == 0)
        {
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!_authService.HasRefreshToken)
        {
            RequiresAuth = true;
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        IReadOnlySet<long> savedArtworkIds = await _storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
        bool isSmall = IsSmallView;

        if (SelectedArtistId is { } targetId)
        {
            PixivArtworkPageResult page = await _apiClient.GetArtistArtworksAsync(targetId, cancellationToken: ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            int orderIndex = 0;
            foreach (PixivArtwork artwork in page.Artworks)
            {
                _rawArtistFeedArtworks.Add(new PixivArtworkCardViewModel(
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

            _singleArtistNextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_singleArtistNextUrl);
        }
        else
        {
            using var gate = new SemaphoreSlim(MaxArtistFeedFanOutConcurrency, MaxArtistFeedFanOutConcurrency);
            var combined = new List<PixivArtwork>();
            PixivApiException? authFailure = null;
            int failures = 0;

            Task[] tasks = artists.Select(artist => Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    PixivArtworkPageResult page = await _apiClient
                        .GetArtistArtworksAsync(artist.ArtistId, cancellationToken: ct)
                        .ConfigureAwait(false);

                    lock (combined)
                    {
                        combined.AddRange(page.Artworks);
                    }
                }
                catch (PixivApiException ex) when (ex.IsAuthenticationRequired)
                {
                    Interlocked.CompareExchange(ref authFailure, ex, null);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    Interlocked.Increment(ref failures);
                }
                finally
                {
                    gate.Release();
                }
            }, ct)).ToArray();

            await Task.WhenAll(tasks).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (authFailure is not null && combined.Count == 0)
            {
                RequiresAuth = true;
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            List<PixivArtwork> merged = combined
                .GroupBy(static a => a.Id)
                .Select(static g => g.First())
                .OrderByDescending(static a => a.CreatedAtUtc)
                .ThenByDescending(static a => a.Id)
                .ToList();

            int orderIndex = 0;
            foreach (PixivArtwork artwork in merged)
            {
                _rawArtistFeedArtworks.Add(new PixivArtworkCardViewModel(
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

            if (merged.Count == 0 && failures > 0)
            {
                ErrorMessage = "Could not load online artworks from saved artists right now.";
            }
        }

        ReprojectActiveList();
        FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReprojectActiveList()
    {
        if (IsShowingArtworksMode)
        {
            PixivBrowseCollectionHelper.Project(
                _rawSavedArtworks,
                SavedArtworks,
                ActiveToolbarFilter,
                ActiveSortField,
                ActiveSortDirection,
                IsSmallView);
        }
        else
        {
            PixivBrowseCollectionHelper.Project(
                _rawArtistFeedArtworks,
                ArtistFeedArtworks,
                ActiveToolbarFilter,
                ActiveSortField,
                ActiveSortDirection,
                IsSmallView);
        }

        OnPropertyChanged(nameof(HasSavedArtworks));
        OnPropertyChanged(nameof(HasArtistFeedArtworks));
        OnPropertyChanged(nameof(ItemCountLabel));
        NotifyVisibilityStates();
    }

    private void SelectArtistFilter(long? artistId, string name)
    {
        if (SelectedArtistId == artistId)
        {
            return;
        }

        SelectedArtistId = artistId;
        SelectedArtistName = name;
        foreach (PixivSavedArtistChipViewModel chip in ArtistChips)
        {
            chip.IsSelected = artistId.HasValue ? chip.ArtistId == artistId.Value : chip.IsAllArtists;
        }

        _ = RefreshAsync();
    }

    private async Task RemoveSavedArtistAsync(long artistId)
    {
        await _storage.RemoveSavedArtistAsync(artistId).ConfigureAwait(true);
        _syncBus.NotifySavedArtistsChanged();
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

    private void NotifyVisibilityStates()
    {
        OnPropertyChanged(nameof(ShowEmptySavedArtworks));
        OnPropertyChanged(nameof(ShowFilteredEmptySavedArtworks));
        OnPropertyChanged(nameof(ShowEmptySavedArtists));
        OnPropertyChanged(nameof(ShowArtistFeedAuthPrompt));
        OnPropertyChanged(nameof(ShowArtistFeedEmpty));
        OnPropertyChanged(nameof(ShowFilteredEmptyArtistFeed));
        OnPropertyChanged(nameof(ShowSavedGridSkeleton));
        OnPropertyChanged(nameof(ShowSavedListSkeleton));
        OnPropertyChanged(nameof(ShowArtistFeedGridSkeleton));
        OnPropertyChanged(nameof(ShowArtistFeedListSkeleton));
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _syncBus.DownloadBridge is not { } bridge)
            {
                return;
            }

            foreach (PixivArtworkCardViewModel card in _rawSavedArtworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }

            foreach (PixivArtworkCardViewModel card in _rawArtistFeedArtworks)
            {
                card.DownloadStatus = bridge.GetArtworkDownloadStatus(card.ArtworkId);
            }
        });
    }

    private void OnSavedArtworksChanged(object? sender, EventArgs e)
    {
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedArtworkBadgesOrReloadAsync());
        }
    }

    private async Task SyncSavedArtworkBadgesOrReloadAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (IsShowingArtworksMode)
        {
            await RefreshAsync().ConfigureAwait(true);
        }
        else
        {
            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            foreach (PixivArtworkCardViewModel card in _rawArtistFeedArtworks)
            {
                card.IsSaved = savedIds.Contains(card.ArtworkId);
            }
        }
    }

    private void OnSavedArtistsChanged(object? sender, EventArgs e)
    {
        if (_hasActivated && IsShowingArtistsMode)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        }
    }

    private void OnAuthStateChanged(object? sender, EventArgs e)
    {
        if (_hasActivated && IsShowingArtistsMode)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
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
        _syncBus.AuthStateChanged -= OnAuthStateChanged;
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
