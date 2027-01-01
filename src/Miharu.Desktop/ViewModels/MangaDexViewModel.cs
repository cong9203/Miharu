using System.Collections.ObjectModel;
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

    public void SetUrlError(string message)
    {
        ErrorMessage = message;
    }

    public void ClearError()
    {
        ErrorMessage = null;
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
    private Task LoadMoreAsync()
    {
        if (!IsRemoteBrowseTab || IsLoading || IsLoadingMore || !CanLoadMore)
        {
            return Task.CompletedTask;
        }

        return LoadBrowsePageAsync(reset: false);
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

    private static void OpenExternalUrl(string externalUrl) =>
        DesktopShellLauncher.TryOpenExternalUrl(externalUrl, "MangaDexViewModel.OpenExternalUrl");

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
