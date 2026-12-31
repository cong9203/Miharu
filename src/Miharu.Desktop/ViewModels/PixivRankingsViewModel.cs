using System.Collections.ObjectModel;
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
/// ViewModel for Pixiv -> Browse supporting <c>Recommended</c> (<c>/v1/illust/recommended</c>, default)
/// and Rankings (<c>Daily</c> / <c>Weekly</c> / <c>Monthly</c>) with age-rating filtering,
/// dynamic client-side filter/sort, and Large/Small/List view modes.
/// </summary>
public sealed partial class PixivRankingsViewModel : SectionViewModelBase, IPixivBrowseToolbarTarget, IDisposable
{
    public static readonly IReadOnlyList<string> FeedOptions = ["Recommended", "Daily", "Weekly", "Monthly"];
    public static readonly IReadOnlyList<string> RecommendedRatingOptions = ["All", "R-18"];
    public static readonly IReadOnlyList<string> RankingRatingOptions = ["All-age", "R-18"];
    private const int MaxRecommendedR18AutoAdvancePages = 2;

    private readonly IPixivApiClient _apiClient;
    private readonly IPixivAuthService _authService;
    private readonly IPixivStorageRepository _storage;
    private readonly PixivRemoteImageLoader _imageLoader;
    private readonly ThemeService _themeService;
    private readonly PixivDataSyncBus _syncBus;
    private readonly Action<PixivArtwork?, long> _openArtwork;
    private readonly Action<PixivArtwork?, long> _readArtwork;
    private readonly Action _openPixivSettings;
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

    private CancellationTokenSource? _loadCts;
    private string? _nextUrl;
    private bool _hasActivated;
    private bool _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private PixivBrowseFeed _selectedFeed = PixivBrowseFeed.Recommended;

    [ObservableProperty]
    private PixivAgeFilter? _selectedRecommendedAgeFilter;

    [ObservableProperty]
    private PixivAgeFilter _selectedAgeFilter = PixivAgeFilter.AllAge;

    [ObservableProperty]
    private PixivRankingPeriod _selectedPeriod = PixivRankingPeriod.Daily;

    private bool _suppressAutoRefresh;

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

    public PixivRankingsViewModel(
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        IPixivStorageRepository storage,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(NavSection.Pixiv, "Browse", "Browse recommended Pixiv artworks and rankings.")
    {
        _apiClient = apiClient;
        _authService = authService;
        _storage = storage;
        _imageLoader = imageLoader;
        _themeService = themeService;
        _syncBus = syncBus;
        _openArtwork = openArtwork;
        _readArtwork = readArtwork;
        _openPixivSettings = openPixivSettings;
        _currentViewMode = initialViewMode;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _syncBus.SavedArtworksChanged += OnSavedArtworksChanged;
        _syncBus.AuthStateChanged += OnAuthStateChanged;
        _syncBus.DownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterOptionsChanged;
    public event EventHandler? ToolbarFiltersChanged;

    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public bool IsRecommendedFeedSelected => SelectedFeed == PixivBrowseFeed.Recommended;
    public bool IsRankingFeedSelected => SelectedFeed != PixivBrowseFeed.Recommended;
    public IReadOnlyList<string> BrowseFeedOptions => FeedOptions;
    public IReadOnlyList<string> BrowseRatingOptions => IsRecommendedFeedSelected ? RecommendedRatingOptions : RankingRatingOptions;

    public string SelectedFeedLabel => SelectedFeed switch
    {
        PixivBrowseFeed.Daily => "Daily",
        PixivBrowseFeed.Weekly => "Weekly",
        PixivBrowseFeed.Monthly => "Monthly",
        _ => "Recommended"
    };

    public string SelectedRatingLabel => IsRecommendedFeedSelected
        ? (SelectedRecommendedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All")
        : (SelectedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All-age");

    public bool IsAllAgeSelected => SelectedAgeFilter == PixivAgeFilter.AllAge;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool IsDailySelected => SelectedPeriod == PixivRankingPeriod.Daily;
    public bool IsWeeklySelected => SelectedPeriod == PixivRankingPeriod.Weekly;
    public bool IsMonthlySelected => SelectedPeriod == PixivRankingPeriod.Monthly;
    public bool IsMonthlyEnabled => PixivRankingModeMapper.IsSupported(SelectedAgeFilter, PixivRankingPeriod.Monthly);
    public string MonthlyTooltip => IsMonthlyEnabled
        ? "Monthly rankings"
        : "Pixiv only provides Daily and Weekly rankings for R-18";

    public string EmptyStateTitle => IsRecommendedFeedSelected ? "No recommended artworks" : "No ranking entries";
    public string EmptyStateMessage => IsRecommendedFeedSelected
        ? (SelectedRecommendedAgeFilter == PixivAgeFilter.R18
            ? "No R-18 artworks were found in the fetched recommendation pages. Try Load More or switch to All."
            : "Try refreshing to load more recommendations.")
        : "Try switching feed or refreshing rankings.";

    public bool HasArtworks => Artworks.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;
    public bool ShowFilteredEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyState => !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count == 0;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;
    public bool ShowGridSkeleton => IsLoading && !HasArtworks && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && IsListView;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;
    public bool IsListView => CurrentViewMode == BrowseViewMode.List;
    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);
    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);
    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    partial void OnSelectedFeedChanged(PixivBrowseFeed value)
    {
        if (value is PixivBrowseFeed.Daily or PixivBrowseFeed.Weekly or PixivBrowseFeed.Monthly)
        {
            PixivRankingPeriod desiredPeriod = value switch
            {
                PixivBrowseFeed.Weekly => PixivRankingPeriod.Weekly,
                PixivBrowseFeed.Monthly => PixivRankingPeriod.Monthly,
                _ => PixivRankingPeriod.Daily
            };

            PixivRankingPeriod effectivePeriod = PixivRankingModeMapper.GetEffectivePeriod(SelectedAgeFilter, desiredPeriod);
            _suppressAutoRefresh = true;
            try
            {
                SelectedPeriod = effectivePeriod;
                if (effectivePeriod != desiredPeriod)
                {
                    SelectedFeed = effectivePeriod switch
                    {
                        PixivRankingPeriod.Weekly => PixivBrowseFeed.Weekly,
                        PixivRankingPeriod.Monthly => PixivBrowseFeed.Monthly,
                        _ => PixivBrowseFeed.Daily
                    };
                }
            }
            finally
            {
                _suppressAutoRefresh = false;
            }
        }

        OnPropertyChanged(nameof(IsRecommendedFeedSelected));
        OnPropertyChanged(nameof(IsRankingFeedSelected));
        OnPropertyChanged(nameof(BrowseRatingOptions));
        OnPropertyChanged(nameof(SelectedFeedLabel));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (_hasActivated && !_suppressAutoRefresh)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedRecommendedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(SelectedRatingLabel));
        OnPropertyChanged(nameof(EmptyStateMessage));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (_hasActivated && !_suppressAutoRefresh && IsRecommendedFeedSelected)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter value)
    {
        if (!PixivRankingModeMapper.IsSupported(value, SelectedPeriod))
        {
            PixivRankingPeriod stepped = PixivRankingModeMapper.GetEffectivePeriod(value, SelectedPeriod);
            _suppressAutoRefresh = true;
            try
            {
                SelectedPeriod = stepped;
                if (IsRankingFeedSelected)
                {
                    SelectedFeed = stepped switch
                    {
                        PixivRankingPeriod.Weekly => PixivBrowseFeed.Weekly,
                        PixivRankingPeriod.Monthly => PixivBrowseFeed.Monthly,
                        _ => PixivBrowseFeed.Daily
                    };
                }
            }
            finally
            {
                _suppressAutoRefresh = false;
            }
        }

        OnPropertyChanged(nameof(IsAllAgeSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(IsMonthlyEnabled));
        OnPropertyChanged(nameof(MonthlyTooltip));
        OnPropertyChanged(nameof(SelectedFeedLabel));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (_hasActivated && !_suppressAutoRefresh && IsRankingFeedSelected)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnSelectedPeriodChanged(PixivRankingPeriod value)
    {
        OnPropertyChanged(nameof(IsDailySelected));
        OnPropertyChanged(nameof(IsWeeklySelected));
        OnPropertyChanged(nameof(IsMonthlySelected));

        if (_hasActivated && !_suppressAutoRefresh && IsRankingFeedSelected)
        {
            _ = RefreshAsync();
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
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
        NotifyVisibilityProperties();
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
        PixivBrowseCollectionHelper.ExtractAuthorOptions(_rawArtworks);

    public IReadOnlyList<string> GetFilterTagOptions() =>
        PixivBrowseCollectionHelper.ExtractTagOptions(_rawArtworks);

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

    public void SetFeedFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        PixivBrowseFeed nextFeed = label switch
        {
            "Daily" => PixivBrowseFeed.Daily,
            "Weekly" => PixivBrowseFeed.Weekly,
            "Monthly" => PixivBrowseFeed.Monthly,
            _ => PixivBrowseFeed.Recommended
        };

        if (SelectedFeed != nextFeed)
        {
            SelectedFeed = nextFeed;
        }
    }

    public void SetRatingFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        bool isR18 = string.Equals(label, "R-18", StringComparison.OrdinalIgnoreCase);
        if (IsRecommendedFeedSelected)
        {
            PixivAgeFilter? nextFilter = isR18 ? PixivAgeFilter.R18 : null;
            if (SelectedRecommendedAgeFilter != nextFilter)
            {
                SelectedRecommendedAgeFilter = nextFilter;
            }
        }
        else
        {
            PixivAgeFilter nextFilter = isR18 ? PixivAgeFilter.R18 : PixivAgeFilter.AllAge;
            if (SelectedAgeFilter != nextFilter)
            {
                SelectedAgeFilter = nextFilter;
            }
        }
    }

    [RelayCommand]
    private void SelectAllAge() => SelectedAgeFilter = PixivAgeFilter.AllAge;

    [RelayCommand]
    private void SelectR18() => SelectedAgeFilter = PixivAgeFilter.R18;

    [RelayCommand]
    private void SelectDaily() => SelectedPeriod = PixivRankingPeriod.Daily;

    [RelayCommand]
    private void SelectWeekly() => SelectedPeriod = PixivRankingPeriod.Weekly;

    [RelayCommand]
    private void SelectMonthly()
    {
        if (IsMonthlyEnabled)
        {
            SelectedPeriod = PixivRankingPeriod.Monthly;
        }
    }

    [RelayCommand]
    private void OpenPixivSettings() => _openPixivSettings();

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
        _nextUrl = null;
        CanLoadMore = false;

        if (!_authService.HasRefreshToken)
        {
            _rawArtworks.Clear();
            Artworks.Clear();
            NotifyVisibilityProperties();
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            RequiresAuth = true;
            IsLoading = false;
            return;
        }

        try
        {
            bool isRecommended = SelectedFeed == PixivBrowseFeed.Recommended;
            List<PixivArtwork> collectedArtworks = [];
            string? nextUrl;

            if (isRecommended)
            {
                PixivAgeFilter? recFilter = SelectedRecommendedAgeFilter;
                PixivArtworkPageResult page = await _apiClient
                    .GetRecommendedArtworksAsync(recFilter, cancellationToken: ct)
                    .ConfigureAwait(true);

                collectedArtworks.AddRange(page.Artworks);
                nextUrl = page.NextUrl;

                // When R-18 client-side filtering yields 0 hits on page 1, auto-advance up to 2 pages.
                int extraPages = 0;
                while (recFilter == PixivAgeFilter.R18 &&
                       collectedArtworks.Count == 0 &&
                       !string.IsNullOrWhiteSpace(nextUrl) &&
                       extraPages < MaxRecommendedR18AutoAdvancePages &&
                       !ct.IsCancellationRequested)
                {
                    extraPages++;
                    PixivArtworkPageResult more = await _apiClient
                        .GetRecommendedArtworksAsync(recFilter, nextUrl, ct)
                        .ConfigureAwait(true);
                    collectedArtworks.AddRange(more.Artworks);
                    nextUrl = more.NextUrl;
                }
            }
            else
            {
                PixivArtworkPageResult page = await _apiClient
                    .GetRankingsAsync(SelectedAgeFilter, SelectedPeriod, cancellationToken: ct)
                    .ConfigureAwait(true);
                collectedArtworks.AddRange(page.Artworks);
                nextUrl = page.NextUrl;
            }

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            _rawArtworks.Clear();
            int rank = 1;
            int orderIndex = 0;
            bool isSmall = IsSmallView;
            foreach (PixivArtwork artwork in collectedArtworks)
            {
                _rawArtworks.Add(new PixivArtworkCardViewModel(
                    artwork,
                    savedIds.Contains(artwork.Id),
                    _imageLoader,
                    _openArtwork,
                    ToggleArtworkSaveAsync,
                    rankPosition: isRecommended ? null : rank++,
                    readArtwork: _readArtwork,
                    originalOrderIndex: orderIndex++,
                    isSmallView: isSmall,
                    downloadBridge: _syncBus.DownloadBridge));
            }

            _nextUrl = nextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(_nextUrl);
            ReprojectArtworks();
            FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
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
            CrashLogger.LogException("PixivRankingsViewModel.RefreshAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load rankings: {ex.Message}";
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
            bool isRecommended = SelectedFeed == PixivBrowseFeed.Recommended;
            PixivArtworkPageResult page = isRecommended
                ? await _apiClient.GetRecommendedArtworksAsync(SelectedRecommendedAgeFilter, _nextUrl).ConfigureAwait(true)
                : await _apiClient.GetRankingsAsync(SelectedAgeFilter, SelectedPeriod, _nextUrl).ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await _storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existingIds = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int rank = _rawArtworks.Count + 1;
            int orderIndex = _rawArtworks.Count;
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
                        rankPosition: isRecommended ? null : rank++,
                        readArtwork: _readArtwork,
                        originalOrderIndex: orderIndex++,
                        isSmallView: isSmall,
                        downloadBridge: _syncBus.DownloadBridge);
                    _rawArtworks.Add(card);
                    if (directAppend)
                    {
                        Artworks.Add(card);
                    }
                }
            }

            _nextUrl = page.NextUrl;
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
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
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
        if (_hasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = SyncSavedStatesAsync());
        }
    }

    private async Task SyncSavedStatesAsync()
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

    private void OnAuthStateChanged(object? sender, EventArgs e)
    {
        if (_hasActivated)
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
        _syncBus.AuthStateChanged -= OnAuthStateChanged;
        _syncBus.DownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
