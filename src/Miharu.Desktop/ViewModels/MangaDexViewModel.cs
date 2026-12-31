using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Unified MangaDex ViewModel supporting <c>Saved</c> (offline-first SQLite with local filtering/sorting),
/// <c>Updates</c> (cached feed + rate-limited cancellable check), and <c>Browse</c>
/// with full MangaDex API v5 filtering, sorting, active filter chips, and Random Manga discovery.
/// </summary>
public sealed partial class MangaDexViewModel : SectionViewModelBase, IDisposable
{
    private const int PageSize = 24;
    private const int UpdatesCheckLimitPerManga = 40;
    private const int MaxStoredUpdatesPerManga = 12;

    private readonly IMangaDexApiClient _apiClient;
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly IMangaDexStorageRepository _storageRepository;
    private readonly MangaDexDataSyncBus _syncBus;
    private readonly MangaDexDownloadBridge _downloadBridge;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action<MangaDexManga> _openMangaDetail;
    private readonly Action<MangaDexUpdateEntry> _openUpdateChapterInReader;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _updateCheckCts;
    private CancellationTokenSource? _randomCts;
    private int _nextOffset;
    private bool _hasLoadedOnce;
    private bool _suppressNextTabReset;
    private string[] _lastLanguages;
    private string[] _lastRatings;
    private bool _disposed;

    // Filter state shared across remote tabs and scoped offline for Saved.
    private string? _filterStatus;
    private string? _filterDemographic;
    private string[]? _filterContentRatingsOverride;
    private readonly List<MangaDexTag> _includedTags = [];
    private readonly List<MangaDexTag> _excludedTags = [];
    private string? _filterAuthorId;
    private string? _filterAuthorName;
    private string? _filterArtistId;
    private string? _filterArtistName;

    [ObservableProperty]
    private MangaDexBrowseTab _activeTab = MangaDexBrowseTab.Browse;

    [ObservableProperty]
    private BrowseViewMode _viewMode = BrowseViewMode.Large;

    [ObservableProperty]
    private string _activeSearchQuery = string.Empty;

    [ObservableProperty]
    private MangaDexBrowseSortField _activeRemoteSortField = MangaDexBrowseSortField.LatestUploaded;

    [ObservableProperty]
    private MangaDexSavedSortField _activeSavedSortField = MangaDexSavedSortField.SavedDate;

    [ObservableProperty]
    private SortDirection _activeSortDirection = SortDirection.Descending;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _isLoadingRandom;

    [ObservableProperty]
    private bool _canLoadMore;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private bool _isDownloadingNewUpdates;

    [ObservableProperty]
    private int _pendingDownloadableUpdatesCount;

    [ObservableProperty]
    private string _updateCheckStatusText = "Check saved titles for new chapters.";

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public MangaDexViewModel(
        IMangaDexApiClient apiClient,
        MangaDexRemoteImageLoader imageLoader,
        IMangaDexStorageRepository storageRepository,
        MangaDexDataSyncBus syncBus,
        MangaDexDownloadBridge downloadBridge,
        AppSettingsService settingsService,
        ThemeService themeService,
        Action<MangaDexManga> openMangaDetail,
        Action<MangaDexUpdateEntry> openUpdateChapterInReader)
        : base(
            NavSection.MangaDex,
            "MangaDex",
            "Browse, save, and read manga from MangaDex.")
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(storageRepository);
        ArgumentNullException.ThrowIfNull(syncBus);
        ArgumentNullException.ThrowIfNull(downloadBridge);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(openMangaDetail);
        ArgumentNullException.ThrowIfNull(openUpdateChapterInReader);

        _apiClient = apiClient;
        _imageLoader = imageLoader;
        _storageRepository = storageRepository;
        _syncBus = syncBus;
        _downloadBridge = downloadBridge;
        _settingsService = settingsService;
        _themeService = themeService;
        _openMangaDetail = openMangaDetail;
        _openUpdateChapterInReader = openUpdateChapterInReader;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _viewMode = settingsService.Current.BrowseViewMode;
        _lastLanguages = [.. settingsService.Current.MangaDexChapterLanguages];
        _lastRatings = [.. settingsService.Current.MangaDexContentRatings];

        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _syncBus.SavedMangaChanged += OnSavedMangaChanged;
        _syncBus.ReadingProgressChanged += OnReadingProgressChanged;
        _syncBus.UpdatesFeedChanged += OnUpdatesFeedChanged;
        _downloadBridge.MangaDexDownloadStatesChanged += OnDownloadStatesChanged;
    }

    public event EventHandler? FilterStateChanged;

    public ObservableCollection<MangaDexCardViewModel> Items { get; } = [];
    public ObservableCollection<MangaDexUpdateItemViewModel> UpdateItems { get; } = [];
    public ObservableCollection<MangaDexActiveFilterChipViewModel> ActiveFilterChips { get; } = [];

    public bool IsSavedSelected => ActiveTab == MangaDexBrowseTab.Saved;
    public bool IsUpdatesSelected => ActiveTab == MangaDexBrowseTab.Updates;
    public bool IsBrowseSelected => ActiveTab == MangaDexBrowseTab.Browse;
    public bool IsBrowseOrSavedTab => !IsUpdatesSelected;
    public bool IsRemoteBrowseTab => ActiveTab == MangaDexBrowseTab.Browse;

    public bool IsGridView => IsBrowseOrSavedTab && ViewMode != BrowseViewMode.List;
    public bool IsListView => IsBrowseOrSavedTab && ViewMode == BrowseViewMode.List;
    public bool IsSmallViewMode => ViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => ViewMode == BrowseViewMode.Small ? 144.0 : 196.0;
    public double GridMaxItemWidth => ViewMode == BrowseViewMode.Small ? 176.0 : 248.0;
    public double GridSpacing => ViewMode == BrowseViewMode.Small ? 12.0 : 16.0;

    public IReadOnlyList<int> GridSkeletonItems => BrowseViewMetrics.GridSkeletonItems;
    public IReadOnlyList<int> ListSkeletonItems => BrowseViewMetrics.ListSkeletonItems;
    public bool ShowGridSkeleton => IsBrowseOrSavedTab && IsLoading && !HasItems && IsGridView;
    public bool ShowListSkeleton => IsBrowseOrSavedTab && IsLoading && !HasItems && IsListView;
    public bool ShowUpdatesSkeleton => IsUpdatesSelected && IsLoading && !HasUpdateItems;

    public bool HasItems => Items.Count > 0;
    public bool HasUpdateItems => UpdateItems.Count > 0;
    public bool CanDownloadNewUpdates => !IsCheckingUpdates && !IsDownloadingNewUpdates && PendingDownloadableUpdatesCount > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasActiveFilters => ActiveFilterChips.Count > 0;
    public bool ShowActiveFilterBanner => HasActiveFilters && IsBrowseOrSavedTab;
    public bool HasActiveSearchQuery => !string.IsNullOrWhiteSpace(ActiveSearchQuery);
    public bool ShowEmptyState => !IsLoading && !HasError && (IsUpdatesSelected ? !HasUpdateItems : !HasItems);
    public bool ShowLoadMoreButton => IsRemoteBrowseTab && CanLoadMore;

    public string? FilterStatus => _filterStatus;
    public string? FilterDemographic => _filterDemographic;
    public IReadOnlyList<string> EffectiveContentRatings => _filterContentRatingsOverride is { Length: > 0 }
        ? _filterContentRatingsOverride
        : _settingsService.Current.MangaDexContentRatings;
    public IReadOnlyList<MangaDexTag> IncludedTags => _includedTags;
    public IReadOnlyList<MangaDexTag> ExcludedTags => _excludedTags;
    public string? FilterAuthorId => _filterAuthorId;
    public string? FilterAuthorName => _filterAuthorName;
    public string? FilterArtistId => _filterArtistId;
    public string? FilterArtistName => _filterArtistName;

    public string EmptyStateTitle => ActiveTab switch
    {
        MangaDexBrowseTab.Saved => HasActiveFilters || HasActiveSearchQuery
            ? "No saved manga match your filters"
            : "No saved manga yet",
        MangaDexBrowseTab.Updates => "No chapter updates yet",
        _ => HasActiveFilters || HasActiveSearchQuery
            ? "No matching manga found"
            : "No manga found"
    };

    public string EmptyStateMessage => ActiveTab switch
    {
        MangaDexBrowseTab.Saved => HasActiveFilters || HasActiveSearchQuery
            ? "Try clearing your search text or active Status / Content Rating filters."
            : "Save titles from Browse or a manga's detail page for quick offline access.",
        MangaDexBrowseTab.Updates => "Save a few titles and click Check Updates to fetch recent chapter releases.",
        _ => HasActiveFilters || HasActiveSearchQuery
            ? "Try adjusting your search query, status, tags, or content rating filters."
            : "Try adjusting your active filters or Chapter Languages / Content Rating in Settings -> Online Sources."
    };

    public void EnsureLoaded()
    {
        if (!_hasLoadedOnce && !IsLoading)
        {
            _hasLoadedOnce = true;
            _ = ReloadCurrentTabAsync();
        }
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (ViewMode == mode)
        {
            return;
        }

        ViewMode = mode;
        bool isSmall = mode == BrowseViewMode.Small;
        foreach (MangaDexCardViewModel card in Items)
        {
            card.IsSmallViewMode = isSmall;
        }
    }

    public void SubmitSearch(string? query)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        ActiveSearchQuery = trimmed;

        if (string.IsNullOrWhiteSpace(trimmed) && ActiveRemoteSortField == MangaDexBrowseSortField.Relevance)
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.LatestUploaded;
        }
        else if (!string.IsNullOrWhiteSpace(trimmed))
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.Relevance;
            ActiveSortDirection = SortDirection.Descending;
        }

        if (IsSavedSelected)
        {
            _hasLoadedOnce = true;
            _ = LoadSavedAsync();
            NotifyFilterStateChanged();
            return;
        }

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
            return;
        }

        _hasLoadedOnce = true;
        NotifyFilterStateChanged();
        _ = LoadBrowsePageAsync(reset: true);
    }

    public void SyncSearchTextCleared()
    {
        bool hadQuery = !string.IsNullOrWhiteSpace(ActiveSearchQuery);
        ActiveSearchQuery = string.Empty;

        if (ActiveRemoteSortField == MangaDexBrowseSortField.Relevance)
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.LatestUploaded;
        }

        if (hadQuery && _hasLoadedOnce && IsBrowseOrSavedTab)
        {
            NotifyFilterStateChanged();
            _ = ReloadCurrentTabAsync();
        }
    }

    public void ApplyRemoteFilters(
        string? status,
        string? demographic,
        IReadOnlyList<string>? contentRatings,
        IReadOnlyList<MangaDexTag> includedTags,
        IReadOnlyList<MangaDexTag> excludedTags)
    {
        _filterStatus = NormalizeOptionalFilter(status);
        _filterDemographic = NormalizeOptionalFilter(demographic);
        _filterContentRatingsOverride = NormalizeContentRatingOverride(contentRatings);

        _includedTags.Clear();
        _includedTags.AddRange(includedTags);
        _excludedTags.Clear();
        _excludedTags.AddRange(excludedTags);

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    public void ApplySavedFilters(string? status, IReadOnlyList<string>? contentRatings)
    {
        _filterStatus = NormalizeOptionalFilter(status);
        _filterContentRatingsOverride = NormalizeContentRatingOverride(contentRatings);

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsSavedSelected)
        {
            _ = LoadSavedAsync();
        }
    }

    public void ApplyTagFilter(MangaDexTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // Mandatory refinement: clear stale TitleQuery so previous search never intersects into 0 results.
        ActiveSearchQuery = string.Empty;
        _filterAuthorId = null;
        _filterAuthorName = null;
        _filterArtistId = null;
        _filterArtistName = null;
        _filterStatus = null;
        _filterDemographic = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _includedTags.Add(tag);

        ActiveRemoteSortField = MangaDexBrowseSortField.MostFollowed;
        ActiveSortDirection = SortDirection.Descending;

        RebuildActiveFilterChips();

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
        }
        else
        {
            _hasLoadedOnce = true;
            _ = LoadBrowsePageAsync(reset: true);
        }

        NotifyFilterStateChanged();
    }

    public void ApplyCreatorFilter(string creatorId, string creatorName, bool isArtist)
    {
        if (string.IsNullOrWhiteSpace(creatorId))
        {
            return;
        }

        // Mandatory refinement: clear stale TitleQuery so previous search never intersects into 0 results.
        ActiveSearchQuery = string.Empty;
        _filterStatus = null;
        _filterDemographic = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _filterAuthorId = isArtist ? null : creatorId.Trim();
        _filterAuthorName = isArtist ? null : creatorName.Trim();
        _filterArtistId = isArtist ? creatorId.Trim() : null;
        _filterArtistName = isArtist ? creatorName.Trim() : null;

        ActiveRemoteSortField = MangaDexBrowseSortField.MostFollowed;
        ActiveSortDirection = SortDirection.Descending;

        RebuildActiveFilterChips();

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
        }
        else
        {
            _hasLoadedOnce = true;
            _ = LoadBrowsePageAsync(reset: true);
        }

        NotifyFilterStateChanged();
    }

    public void ResetFilters()
    {
        _filterStatus = null;
        _filterDemographic = null;
        _filterContentRatingsOverride = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _filterAuthorId = null;
        _filterAuthorName = null;
        _filterArtistId = null;
        _filterArtistName = null;

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    [RelayCommand]
    private void ClearAllFilters() => ResetFilters();

    public void SetRemoteSort(MangaDexBrowseSortField field, SortDirection direction)
    {
        if (field == MangaDexBrowseSortField.Relevance && !HasActiveSearchQuery)
        {
            field = MangaDexBrowseSortField.MostFollowed;
        }

        ActiveRemoteSortField = field;
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsRemoteBrowseTab)
        {
            _ = LoadBrowsePageAsync(reset: true);
        }
    }

    public void SetSavedSort(MangaDexSavedSortField field, SortDirection direction)
    {
        ActiveSavedSortField = field;
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsSavedSelected)
        {
            _ = LoadSavedAsync();
        }
    }

    public void SetSortDirection(SortDirection direction)
    {
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    public void SetUrlError(string message)
    {
        ErrorMessage = message;
    }

    public void ClearError()
    {
        ErrorMessage = null;
    }

    public MangaDexBrowseQuery BuildCurrentQuery()
    {
        AppSettings settings = _settingsService.Current;
        string? titleQuery = string.IsNullOrWhiteSpace(ActiveSearchQuery) ? null : ActiveSearchQuery.Trim();
        MangaDexBrowseSortField effectiveSort = ActiveRemoteSortField == MangaDexBrowseSortField.Relevance && titleQuery is null
            ? MangaDexBrowseSortField.MostFollowed
            : ActiveRemoteSortField;

        return new MangaDexBrowseQuery(
            TitleQuery: titleQuery,
            Status: _filterStatus,
            PublicationDemographic: _filterDemographic,
            ContentRatings: EffectiveContentRatings,
            Languages: settings.MangaDexChapterLanguages,
            IncludedTags: [.. _includedTags],
            ExcludedTags: [.. _excludedTags],
            AuthorId: _filterAuthorId,
            AuthorName: _filterAuthorName,
            ArtistId: _filterArtistId,
            ArtistName: _filterArtistName,
            SortField: effectiveSort,
            SortDirection: ActiveSortDirection,
            RequireAvailableChapters: titleQuery is null && !HasActiveFilters);
    }

    partial void OnActiveTabChanged(MangaDexBrowseTab value)
    {
        if (value != MangaDexBrowseTab.Updates)
        {
            CancelActiveUpdateCheck();
        }

        if (_suppressNextTabReset)
        {
            _suppressNextTabReset = false;
        }
        else if (value == MangaDexBrowseTab.Browse)
        {
            ActiveRemoteSortField = MangaDexSortHelper.ResolveDefaultSortForTab(value, HasActiveSearchQuery);
            ActiveSortDirection = SortDirection.Descending;
        }
        else if (value == MangaDexBrowseTab.Saved)
        {
            ActiveSavedSortField = MangaDexSavedSortField.SavedDate;
            ActiveSortDirection = SortDirection.Descending;
        }

        RebuildActiveFilterChips();

        OnPropertyChanged(nameof(IsSavedSelected));
        OnPropertyChanged(nameof(IsUpdatesSelected));
        OnPropertyChanged(nameof(IsBrowseSelected));
        OnPropertyChanged(nameof(IsBrowseOrSavedTab));
        OnPropertyChanged(nameof(IsRemoteBrowseTab));
        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowActiveFilterBanner));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
        OnPropertyChanged(nameof(ShowUpdatesSkeleton));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));

        NotifyFilterStateChanged();

        _hasLoadedOnce = true;
        _ = ReloadCurrentTabAsync();
    }

    partial void OnViewModeChanged(BrowseViewMode value)
    {
        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallViewMode));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    partial void OnActiveSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveSearchQuery));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
        OnPropertyChanged(nameof(ShowUpdatesSkeleton));
    }
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    [RelayCommand]
    private void SelectSavedTab() => ActiveTab = MangaDexBrowseTab.Saved;

    [RelayCommand]
    private void SelectUpdatesTab() => ActiveTab = MangaDexBrowseTab.Updates;

    [RelayCommand]
    private void SelectBrowseTab() => ActiveTab = MangaDexBrowseTab.Browse;

    [RelayCommand]
    private Task RefreshAsync()
    {
        _hasLoadedOnce = true;
        return ReloadCurrentTabAsync();
    }

    [RelayCommand]
    private async Task OpenRandomMangaAsync()
    {
        if (_disposed || IsLoadingRandom)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _randomCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoadingRandom = true;
        ErrorMessage = null;

        try
        {
            IReadOnlyList<string> ratings = EffectiveContentRatings;
            string[]? includedIds = _includedTags.Count > 0 ? _includedTags.Select(static t => t.Id).ToArray() : null;
            string[]? excludedIds = _excludedTags.Count > 0 ? _excludedTags.Select(static t => t.Id).ToArray() : null;

            MangaDexManga randomManga = await _apiClient
                .GetRandomMangaAsync(ratings, includedIds, excludedIds, ct)
                .ConfigureAwait(true);

            if (!ct.IsCancellationRequested && !_disposed)
            {
                _openMangaDetail(randomManga);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.OpenRandomMangaAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not fetch a random manga: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingRandom = false;
            }
        }
    }

    [RelayCommand]
    private Task LoadMoreAsync()
    {
        if (!IsRemoteBrowseTab || IsLoading || IsLoadingMore || !CanLoadMore)
        {
            return Task.CompletedTask;
        }

        return LoadBrowsePageAsync(reset: false);
    }

    [RelayCommand]
    private void CancelUpdateCheck() => CancelActiveUpdateCheck();

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (_disposed || IsCheckingUpdates)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _updateCheckCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsCheckingUpdates = true;
        ErrorMessage = null;

        try
        {
            IReadOnlyList<MangaDexSavedMangaRecord> savedList = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (savedList.Count == 0)
            {
                UpdateCheckStatusText = "No saved manga to check.";
                return;
            }

            AppSettings settings = _settingsService.Current;
            IReadOnlyList<string> languages = settings.MangaDexChapterLanguages;
            IReadOnlyList<string> ratings = settings.MangaDexContentRatings;
            DateTimeOffset checkedAt = DateTimeOffset.UtcNow;

            int checkedCount = 0;
            int errorCount = 0;
            int totalNewChapters = 0;
            int totalAutoQueued = 0;

            for (int i = 0; i < savedList.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                MangaDexSavedMangaRecord saved = savedList[i];
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Checking {i + 1} / {savedList.Count}: {saved.Title}");

                try
                {
                    IReadOnlySet<string> previousCachedIds = await _storageRepository
                        .GetUpdateChapterIdsForMangaAsync(saved.MangaId, ct)
                        .ConfigureAwait(true);

                    bool isFirstCheck = saved.LastCheckedAtUtc is null && previousCachedIds.Count == 0;

                    MangaDexPagedResult<MangaDexChapter> feed = await _apiClient
                        .GetMangaChaptersAsync(
                            mangaId: saved.MangaId,
                            languages: languages,
                            contentRatings: ratings,
                            ascending: false,
                            limit: UpdatesCheckLimitPerManga,
                            offset: 0,
                            cancellationToken: ct)
                        .ConfigureAwait(true);

                    IReadOnlyDictionary<string, MangaDexReadingProgress> progressMap = await _storageRepository
                        .GetReadingProgressForMangaAsync(saved.MangaId, ct)
                        .ConfigureAwait(true);

                    int unreadCount = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                        feed.Items,
                        progressMap,
                        languages);

                    IReadOnlyList<MangaDexChapter> dedupDesc = MangaDexChapterDeduplicator.Deduplicate(
                        feed.Items,
                        languages,
                        ascending: false);

                    // Count newly discovered unread non-external chapters across checked titles.
                    IReadOnlyList<MangaDexChapter> newCandidates = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                        chapters: feed.Items,
                        progressByChapterId: progressMap,
                        preferredLanguages: languages,
                        isAlreadyInQueueOrCompleted: _ => false,
                        onlyNewlyDiscovered: true,
                        previousCachedChapterIds: previousCachedIds,
                        firstCheckBaselineUtc: isFirstCheck ? saved.SavedAtUtc : null);
                    totalNewChapters += newCandidates.Count;

                    if (settings.MangaDexAutoDownloadUpdates && saved.AutoDownloadUpdates)
                    {
                        IReadOnlyList<MangaDexChapter> toAutoQueue = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                            chapters: feed.Items,
                            progressByChapterId: progressMap,
                            preferredLanguages: languages,
                            isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null,
                            onlyNewlyDiscovered: true,
                            previousCachedChapterIds: previousCachedIds,
                            firstCheckBaselineUtc: isFirstCheck ? saved.SavedAtUtc : null);

                        if (toAutoQueue.Count > 0)
                        {
                            (int added, _) = await _downloadBridge
                                .EnqueueChaptersBatchAsync(saved.ToMangaDexManga(), toAutoQueue, ct)
                                .ConfigureAwait(true);
                            totalAutoQueued += added;
                        }
                    }

                    // Always persist LastCheckedAtUtc even when 0 new chapters were found so subsequent
                    // checks transition cleanly past the first-check SavedAtUtc baseline.
                    MangaDexChapter? latest = dedupDesc.Count > 0 ? dedupDesc[0] : null;
                    await _storageRepository.UpdateSavedMangaCheckStateAsync(
                        mangaId: saved.MangaId,
                        lastCheckedAtUtc: checkedAt,
                        latestChapterId: latest?.Id,
                        latestChapterNumber: latest?.ChapterNumber,
                        latestChapterTitle: latest?.Title,
                        latestChapterPublishAtUtc: latest?.PublishAtUtc,
                        unreadCount: unreadCount,
                        cancellationToken: ct).ConfigureAwait(true);

                    var updateEntries = dedupDesc
                        .OrderByDescending(static c => c.PublishAtUtc)
                        .Take(MaxStoredUpdatesPerManga)
                        .Select(c => new MangaDexUpdateEntry(
                            ChapterId: c.Id,
                            MangaId: saved.MangaId,
                            MangaTitle: saved.Title,
                            MangaCoverUrl: saved.CoverUrl,
                            Volume: c.Volume,
                            ChapterNumber: c.ChapterNumber,
                            ChapterTitle: c.Title,
                            TranslatedLanguage: c.TranslatedLanguage,
                            ScanlationGroup: c.ScanlationGroup,
                            PageCount: c.PageCount,
                            ExternalUrl: c.ExternalUrl,
                            PublishAtUtc: c.PublishAtUtc,
                            CheckedAtUtc: checkedAt))
                        .ToList();

                    await _storageRepository.ReplaceUpdatesForMangaAsync(saved.MangaId, updateEntries, ct)
                        .ConfigureAwait(true);

                    checkedCount++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errorCount++;
                    CrashLogger.LogException("MangaDexViewModel.CheckUpdatesAsync.Item", ex, $"MangaId={saved.MangaId}");
                }
            }

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (totalAutoQueued > 0)
            {
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Found {totalNewChapters} new {(totalNewChapters == 1 ? "chapter" : "chapters")} · {totalAutoQueued} queued for download");
            }
            else if (totalNewChapters > 0)
            {
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Found {totalNewChapters} new {(totalNewChapters == 1 ? "chapter" : "chapters")} · {DateTimeOffset.Now:HH:mm}");
            }
            else
            {
                UpdateCheckStatusText = errorCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} / {savedList.Count} ({errorCount} failed).")
                    : string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} saved {(checkedCount == 1 ? "title" : "titles")} · {DateTimeOffset.Now:HH:mm}");
            }

            _syncBus.NotifyUpdatesFeedChanged();
            _syncBus.NotifySavedMangaChanged();

            if (IsUpdatesSelected)
            {
                await LoadUpdatesFromCacheAsync(ct).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed)
            {
                UpdateCheckStatusText = "Update check cancelled.";
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.CheckUpdatesAsync", ex);
            if (!_disposed)
            {
                ErrorMessage = $"Could not check updates: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsCheckingUpdates = false;
                OnPropertyChanged(nameof(CanDownloadNewUpdates));
            }
        }
    }

    [RelayCommand]
    private async Task DownloadNewUpdatesAsync()
    {
        if (_disposed || IsCheckingUpdates || IsDownloadingNewUpdates || UpdateItems.Count == 0)
        {
            return;
        }

        IsDownloadingNewUpdates = true;
        OnPropertyChanged(nameof(CanDownloadNewUpdates));

        try
        {
            IReadOnlyList<string> languages = _settingsService.Current.MangaDexChapterLanguages;
            int totalAdded = 0;
            int totalSkipped = 0;

            var grouped = UpdateItems
                .Select(static item => item.Entry)
                .GroupBy(static e => e.MangaId, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (IGrouping<string, MangaDexUpdateEntry> group in grouped)
            {
                MangaDexSavedMangaRecord? saved = await _storageRepository
                    .GetSavedMangaByIdAsync(group.Key)
                    .ConfigureAwait(true);
                if (saved is null)
                {
                    continue;
                }

                IReadOnlyDictionary<string, MangaDexReadingProgress> progressMap = await _storageRepository
                    .GetReadingProgressForMangaAsync(group.Key)
                    .ConfigureAwait(true);

                IReadOnlyList<MangaDexChapter> chapters = group
                    .Select(static e => e.ToMangaDexChapter())
                    .ToList();

                IReadOnlyList<MangaDexChapter> toDownload = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                    chapters: chapters,
                    progressByChapterId: progressMap,
                    preferredLanguages: languages,
                    isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null);

                if (toDownload.Count == 0)
                {
                    continue;
                }

                (int added, int duplicates) = await _downloadBridge
                    .EnqueueChaptersBatchAsync(saved.ToMangaDexManga(), toDownload)
                    .ConfigureAwait(true);
                totalAdded += added;
                totalSkipped += duplicates;
            }

            RefreshPendingDownloadableUpdatesCount();

            if (totalAdded > 0)
            {
                UpdateCheckStatusText = totalSkipped > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Queued {totalAdded} {(totalAdded == 1 ? "chapter" : "chapters")} ({totalSkipped} already active).")
                    : string.Create(CultureInfo.InvariantCulture, $"Queued {totalAdded} {(totalAdded == 1 ? "chapter" : "chapters")} for download.");
            }
            else
            {
                UpdateCheckStatusText = "No new unread chapters to download.";
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.DownloadNewUpdatesAsync", ex);
            ErrorMessage = $"Could not queue updates: {ex.Message}";
        }
        finally
        {
            if (!_disposed)
            {
                IsDownloadingNewUpdates = false;
                OnPropertyChanged(nameof(CanDownloadNewUpdates));
            }
        }
    }

    partial void OnIsCheckingUpdatesChanged(bool value) => OnPropertyChanged(nameof(CanDownloadNewUpdates));
    partial void OnIsDownloadingNewUpdatesChanged(bool value) => OnPropertyChanged(nameof(CanDownloadNewUpdates));
    partial void OnPendingDownloadableUpdatesCountChanged(int value) => OnPropertyChanged(nameof(CanDownloadNewUpdates));

    private Task ReloadCurrentTabAsync() => ActiveTab switch
    {
        MangaDexBrowseTab.Saved => LoadSavedAsync(),
        MangaDexBrowseTab.Updates => LoadUpdatesAsync(),
        _ => LoadBrowsePageAsync(reset: true)
    };

    private async Task LoadSavedAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();
        Items.Clear();
        CanLoadMore = false;
        ErrorMessage = null;
        IsLoading = true;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowEmptyState));

        try
        {
            IReadOnlyList<MangaDexSavedMangaRecord> savedRecords = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            var filterQuery = new MangaDexBrowseQuery(
                TitleQuery: string.IsNullOrWhiteSpace(ActiveSearchQuery) ? null : ActiveSearchQuery.Trim(),
                Status: _filterStatus,
                ContentRatings: _filterContentRatingsOverride);

            IEnumerable<MangaDexSavedMangaRecord> filtered = savedRecords
                .Where(r => filterQuery.MatchesSavedRecord(r));

            IReadOnlyList<MangaDexSavedMangaRecord> sorted = MangaDexBrowseQuery.SortSavedRecords(
                filtered,
                ActiveSavedSortField,
                ActiveSortDirection);

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexSavedMangaRecord rec in sorted)
            {
                Items.Add(new MangaDexCardViewModel(
                    manga: rec.ToMangaDexManga(),
                    imageLoader: _imageLoader,
                    openDetail: _openMangaDetail,
                    isSmallViewMode: isSmall,
                    isSaved: true,
                    unreadCount: rec.SafeUnreadCount,
                    toggleSaveAsync: ToggleSaveFromCardAsync));
            }

            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadSavedAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load saved MangaDex titles: {ex.Message}";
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

    private async Task LoadUpdatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();
        ErrorMessage = null;
        IsLoading = true;
        CanLoadMore = false;
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowEmptyState));

        try
        {
            await LoadUpdatesFromCacheAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadUpdatesAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load cached updates: {ex.Message}";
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

    private async Task LoadUpdatesFromCacheAsync(CancellationToken ct)
    {
        IReadOnlyList<MangaDexUpdateEntry> entries = await _storageRepository
            .GetRecentUpdatesAsync(limit: 150, ct)
            .ConfigureAwait(true);

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        var completedByManga = new Dictionary<string, IReadOnlyDictionary<string, MangaDexReadingProgress>>(StringComparer.OrdinalIgnoreCase);
        foreach (string mangaId in entries.Select(static e => e.MangaId).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            completedByManga[mangaId] = await _storageRepository
                .GetReadingProgressForMangaAsync(mangaId, ct)
                .ConfigureAwait(true);
        }

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        UpdateItems.Clear();
        foreach (MangaDexUpdateEntry entry in entries)
        {
            bool isCompleted = completedByManga.TryGetValue(entry.MangaId, out var map) &&
                               map.TryGetValue(entry.ChapterId, out MangaDexReadingProgress? prog) &&
                               prog.IsCompleted;

            UpdateItems.Add(new MangaDexUpdateItemViewModel(
                entry: entry,
                isCompleted: isCompleted,
                imageLoader: _imageLoader,
                openMangaAction: OpenMangaFromUpdate,
                readChapterAction: _openUpdateChapterInReader,
                openExternalAction: OpenExternalUrl));
        }

        if (entries.Count > 0 && !IsCheckingUpdates)
        {
            DateTimeOffset latestCheck = entries.Max(static e => e.CheckedAtUtc).ToLocalTime();
            UpdateCheckStatusText = $"Last checked {latestCheck:yyyy-MM-dd HH:mm}";
        }

        RefreshPendingDownloadableUpdatesCount();
        OnPropertyChanged(nameof(HasUpdateItems));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    private void RefreshPendingDownloadableUpdatesCount()
    {
        if (UpdateItems.Count == 0)
        {
            PendingDownloadableUpdatesCount = 0;
            return;
        }

        IReadOnlyList<string> languages = _settingsService.Current.MangaDexChapterLanguages;
        int count = 0;

        foreach (IGrouping<string, MangaDexUpdateItemViewModel> group in UpdateItems.GroupBy(static i => i.Entry.MangaId, StringComparer.OrdinalIgnoreCase))
        {
            var progressMap = new Dictionary<string, MangaDexReadingProgress>(StringComparer.OrdinalIgnoreCase);
            var chapters = new List<MangaDexChapter>();

            foreach (MangaDexUpdateItemViewModel item in group)
            {
                chapters.Add(item.Entry.ToMangaDexChapter());
                if (item.IsCompleted)
                {
                    progressMap[item.Entry.ChapterId] = new MangaDexReadingProgress(
                        item.Entry.MangaId,
                        item.Entry.ChapterId,
                        LastPageIndex: 0,
                        TotalPages: Math.Max(0, item.Entry.PageCount),
                        IsCompleted: true,
                        UpdatedAtUtc: DateTimeOffset.UtcNow);
                }
            }

            IReadOnlyList<MangaDexChapter> downloadable = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                chapters: chapters,
                progressByChapterId: progressMap,
                preferredLanguages: languages,
                isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null);
            count += downloadable.Count;
        }

        PendingDownloadableUpdatesCount = count;
    }

    private async Task LoadBrowsePageAsync(bool reset)
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();

        if (reset)
        {
            _nextOffset = 0;
            Items.Clear();
            CanLoadMore = false;
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowLoadMoreButton));
            OnPropertyChanged(nameof(ShowEmptyState));
            IsLoading = true;
        }
        else
        {
            IsLoadingMore = true;
        }

        ErrorMessage = null;

        try
        {
            MangaDexBrowseQuery query = BuildCurrentQuery();
            int offset = reset ? 0 : _nextOffset;

            MangaDexPagedResult<MangaDexManga> result = await _apiClient
                .BrowseMangaAsync(query, PageSize, offset, ct)
                .ConfigureAwait(true);

            IReadOnlyList<MangaDexSavedMangaRecord> savedRecords = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            var savedLookup = savedRecords.ToDictionary(static r => r.MangaId, StringComparer.OrdinalIgnoreCase);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexManga manga in result.Items)
            {
                bool isSaved = savedLookup.TryGetValue(manga.Id, out MangaDexSavedMangaRecord? savedRec);
                Items.Add(new MangaDexCardViewModel(
                    manga: manga,
                    imageLoader: _imageLoader,
                    openDetail: _openMangaDetail,
                    isSmallViewMode: isSmall,
                    isSaved: isSaved,
                    unreadCount: savedRec?.SafeUnreadCount ?? 0,
                    toggleSaveAsync: ToggleSaveFromCardAsync));
            }

            _nextOffset = result.Offset + result.Items.Count;
            CanLoadMore = result.HasMore && result.Items.Count > 0;

            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowLoadMoreButton));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadBrowsePageAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load MangaDex feed: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                IsLoadingMore = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    private void RebuildActiveFilterChips()
    {
        ActiveFilterChips.Clear();

        if (!string.IsNullOrWhiteSpace(_filterStatus))
        {
            string label = $"Status: {char.ToUpperInvariant(_filterStatus[0])}{_filterStatus[1..]}";
            ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel(label, isExclude: false, () =>
            {
                _filterStatus = null;
                RebuildActiveFilterChips();
                NotifyFilterStateChanged();
                _ = ReloadCurrentTabAsync();
            }));
        }

        if (_filterContentRatingsOverride is { Length: > 0 } &&
            BuildCurrentQuery().HasContentRatingOverride(_settingsService.Current.MangaDexContentRatings))
        {
            string joined = string.Join(", ", _filterContentRatingsOverride.Select(MangaDexContentRating.GetDisplayLabel));
            ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Rating: {joined}", isExclude: false, () =>
            {
                _filterContentRatingsOverride = null;
                RebuildActiveFilterChips();
                NotifyFilterStateChanged();
                _ = ReloadCurrentTabAsync();
            }));
        }

        if (IsRemoteBrowseTab)
        {
            if (!string.IsNullOrWhiteSpace(_filterDemographic))
            {
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel(
                    $"Demographic: {MangaDexPublicationDemographic.GetDisplayLabel(_filterDemographic)}",
                    isExclude: false,
                    () =>
                    {
                        _filterDemographic = null;
                        RebuildActiveFilterChips();
                        NotifyFilterStateChanged();
                        _ = ReloadCurrentTabAsync();
                    }));
            }

            if (!string.IsNullOrWhiteSpace(_filterAuthorId))
            {
                string authorLabel = string.IsNullOrWhiteSpace(_filterAuthorName) ? _filterAuthorId : _filterAuthorName;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Author: {authorLabel}", isExclude: false, () =>
                {
                    _filterAuthorId = null;
                    _filterAuthorName = null;
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            if (!string.IsNullOrWhiteSpace(_filterArtistId))
            {
                string artistLabel = string.IsNullOrWhiteSpace(_filterArtistName) ? _filterArtistId : _filterArtistName;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Artist: {artistLabel}", isExclude: false, () =>
                {
                    _filterArtistId = null;
                    _filterArtistName = null;
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            foreach (MangaDexTag tag in _includedTags.ToList())
            {
                MangaDexTag captured = tag;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"+ {tag.Name}", isExclude: false, () =>
                {
                    _includedTags.RemoveAll(t => string.Equals(t.Id, captured.Id, StringComparison.OrdinalIgnoreCase));
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            foreach (MangaDexTag tag in _excludedTags.ToList())
            {
                MangaDexTag captured = tag;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"− {tag.Name}", isExclude: true, () =>
                {
                    _excludedTags.RemoveAll(t => string.Equals(t.Id, captured.Id, StringComparison.OrdinalIgnoreCase));
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }
        }

        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(ShowActiveFilterBanner));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
    }

    private void NotifyFilterStateChanged() => FilterStateChanged?.Invoke(this, EventArgs.Empty);

    private static string? NormalizeOptionalFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant();
    }

    private string[]? NormalizeContentRatingOverride(IReadOnlyList<string>? ratings)
    {
        if (ratings is null || ratings.Count == 0)
        {
            return null;
        }

        string[] sanitized = MangaDexContentRating.SanitizeRatings(ratings);
        string[] defaults = MangaDexContentRating.SanitizeRatings(_settingsService.Current.MangaDexContentRatings);
        if (sanitized.Length == defaults.Length &&
            sanitized.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(defaults))
        {
            return null;
        }

        return sanitized;
    }

    private async Task ToggleSaveFromCardAsync(MangaDexCardViewModel card)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (card.IsSaved)
            {
                await _storageRepository.UnsaveMangaAsync(card.Manga.Id).ConfigureAwait(true);
                card.IsSaved = false;
                card.UnreadCount = 0;
            }
            else
            {
                var record = MangaDexSavedMangaRecord.FromManga(card.Manga, DateTimeOffset.UtcNow);
                await _storageRepository.SaveMangaAsync(record).ConfigureAwait(true);
                card.IsSaved = true;
            }

            _syncBus.NotifySavedMangaChanged(card.Manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.ToggleSaveFromCardAsync", ex, $"MangaId={card.Manga.Id}");
            ErrorMessage = $"Could not update saved state: {ex.Message}";
        }
    }

    private async void OpenMangaFromUpdate(MangaDexUpdateEntry entry)
    {
        try
        {
            MangaDexSavedMangaRecord? saved = await _storageRepository
                .GetSavedMangaByIdAsync(entry.MangaId)
                .ConfigureAwait(true);

            MangaDexManga manga = saved?.ToMangaDexManga() ?? new MangaDexManga(
                Id: entry.MangaId,
                Title: entry.MangaTitle,
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            _openMangaDetail(manga);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.OpenMangaFromUpdate", ex, $"MangaId={entry.MangaId}");
        }
    }

    private static void OpenExternalUrl(string externalUrl)
    {
        if (!Uri.TryCreate(externalUrl, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.OpenExternalUrl", ex, $"Url={uri.AbsoluteUri}");
        }
    }

    private CancellationToken ResetLoadCts()
    {
        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _loadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        return nextCts.Token;
    }

    private void CancelActiveUpdateCheck()
    {
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _updateCheckCts, null);
        prevCts?.Cancel();
        prevCts?.Dispose();
    }

    private void OnSavedMangaChanged(object? sender, string? mangaId)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (IsSavedSelected)
            {
                _ = LoadSavedAsync();
            }
            else if (IsRemoteBrowseTab)
            {
                _ = SyncBrowseCardStatesAsync();
            }
        }, DispatcherPriority.Background);
    }

    private void OnReadingProgressChanged(object? sender, string? mangaId)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (IsSavedSelected)
            {
                _ = LoadSavedAsync();
            }
            else if (IsUpdatesSelected)
            {
                _ = LoadUpdatesAsync();
            }
            else if (IsRemoteBrowseTab)
            {
                _ = SyncBrowseCardStatesAsync();
            }
        }, DispatcherPriority.Background);
    }

    private void OnDownloadStatesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && UpdateItems.Count > 0)
            {
                RefreshPendingDownloadableUpdatesCount();
            }
        }, DispatcherPriority.Background);
    }

    private void OnUpdatesFeedChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && IsUpdatesSelected && !IsCheckingUpdates)
            {
                _ = LoadUpdatesAsync();
            }
        }, DispatcherPriority.Background);
    }

    private async Task SyncBrowseCardStatesAsync()
    {
        try
        {
            IReadOnlyList<MangaDexSavedMangaRecord> savedRecords = await _storageRepository
                .GetSavedMangaAsync()
                .ConfigureAwait(true);

            if (_disposed)
            {
                return;
            }

            var lookup = savedRecords.ToDictionary(static r => r.MangaId, StringComparer.OrdinalIgnoreCase);
            foreach (MangaDexCardViewModel card in Items)
            {
                if (lookup.TryGetValue(card.Manga.Id, out MangaDexSavedMangaRecord? rec))
                {
                    card.IsSaved = true;
                    card.UnreadCount = rec.SafeUnreadCount;
                }
                else
                {
                    card.IsSaved = false;
                    card.UnreadCount = 0;
                }
            }
        }
        catch
        {
            // Non-critical background sync.
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
            }
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_disposed)
        {
            return;
        }

        bool filtersChanged =
            !_lastLanguages.SequenceEqual(settings.MangaDexChapterLanguages, StringComparer.OrdinalIgnoreCase) ||
            !_lastRatings.SequenceEqual(settings.MangaDexContentRatings, StringComparer.OrdinalIgnoreCase);

        if (!filtersChanged)
        {
            return;
        }

        _lastLanguages = [.. settings.MangaDexChapterLanguages];
        _lastRatings = [.. settings.MangaDexContentRatings];

        if (_hasLoadedOnce && IsRemoteBrowseTab)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = LoadBrowsePageAsync(reset: true);
                }
            });
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _syncBus.SavedMangaChanged -= OnSavedMangaChanged;
        _syncBus.ReadingProgressChanged -= OnReadingProgressChanged;
        _syncBus.UpdatesFeedChanged -= OnUpdatesFeedChanged;
        _downloadBridge.MangaDexDownloadStatesChanged -= OnDownloadStatesChanged;

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();

        CancellationTokenSource? randomCts = Interlocked.Exchange(ref _randomCts, null);
        randomCts?.Cancel();
        randomCts?.Dispose();

        CancelActiveUpdateCheck();
    }
}
