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
/// Unified MangaDex ViewModel supporting <c>Saved</c> (offline-first SQLite), <c>Updates</c>
/// (cached feed + rate-limited cancellable check), <c>Latest</c>, <c>Popular</c>, and <c>Search</c>.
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
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action<MangaDexManga> _openMangaDetail;
    private readonly Action<MangaDexUpdateEntry> _openUpdateChapterInReader;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _updateCheckCts;
    private int _nextOffset;
    private bool _hasLoadedOnce;
    private string[] _lastLanguages;
    private string[] _lastRatings;
    private bool _disposed;

    [ObservableProperty]
    private MangaDexBrowseTab _activeTab = MangaDexBrowseTab.Latest;

    [ObservableProperty]
    private BrowseViewMode _viewMode = BrowseViewMode.Large;

    [ObservableProperty]
    private string _activeSearchQuery = string.Empty;

    [ObservableProperty]
    private SettingsOptionItem<string> _selectedStatusFilter;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private bool _canLoadMore;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private string _updateCheckStatusText = "Check saved titles for new chapters.";

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public MangaDexViewModel(
        IMangaDexApiClient apiClient,
        MangaDexRemoteImageLoader imageLoader,
        IMangaDexStorageRepository storageRepository,
        MangaDexDataSyncBus syncBus,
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
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(openMangaDetail);
        ArgumentNullException.ThrowIfNull(openUpdateChapterInReader);

        _apiClient = apiClient;
        _imageLoader = imageLoader;
        _storageRepository = storageRepository;
        _syncBus = syncBus;
        _settingsService = settingsService;
        _themeService = themeService;
        _openMangaDetail = openMangaDetail;
        _openUpdateChapterInReader = openUpdateChapterInReader;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;
        _viewMode = settingsService.Current.BrowseViewMode;
        _lastLanguages = [.. settingsService.Current.MangaDexChapterLanguages];
        _lastRatings = [.. settingsService.Current.MangaDexContentRatings];

        StatusFilterOptions =
        [
            new SettingsOptionItem<string>("all", "All Statuses"),
            new SettingsOptionItem<string>("ongoing", "Ongoing"),
            new SettingsOptionItem<string>("completed", "Completed"),
            new SettingsOptionItem<string>("hiatus", "Hiatus"),
            new SettingsOptionItem<string>("cancelled", "Cancelled")
        ];
        _selectedStatusFilter = StatusFilterOptions[0];

        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _syncBus.SavedMangaChanged += OnSavedMangaChanged;
        _syncBus.ReadingProgressChanged += OnReadingProgressChanged;
        _syncBus.UpdatesFeedChanged += OnUpdatesFeedChanged;
    }

    public ObservableCollection<MangaDexCardViewModel> Items { get; } = [];
    public ObservableCollection<MangaDexUpdateItemViewModel> UpdateItems { get; } = [];
    public IReadOnlyList<SettingsOptionItem<string>> StatusFilterOptions { get; }

    public bool IsSavedSelected => ActiveTab == MangaDexBrowseTab.Saved;
    public bool IsUpdatesSelected => ActiveTab == MangaDexBrowseTab.Updates;
    public bool IsLatestSelected => ActiveTab == MangaDexBrowseTab.Latest;
    public bool IsPopularSelected => ActiveTab == MangaDexBrowseTab.Popular;
    public bool IsSearchSelected => ActiveTab == MangaDexBrowseTab.Search;
    public bool IsBrowseOrSavedTab => !IsUpdatesSelected;
    public bool IsRemoteBrowseTab => ActiveTab is MangaDexBrowseTab.Latest or MangaDexBrowseTab.Popular or MangaDexBrowseTab.Search;

    public bool IsGridView => IsBrowseOrSavedTab && ViewMode != BrowseViewMode.List;
    public bool IsListView => IsBrowseOrSavedTab && ViewMode == BrowseViewMode.List;
    public bool IsSmallViewMode => ViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => ViewMode == BrowseViewMode.Small ? 144.0 : 196.0;
    public double GridMaxItemWidth => ViewMode == BrowseViewMode.Small ? 176.0 : 248.0;
    public double GridSpacing => ViewMode == BrowseViewMode.Small ? 12.0 : 16.0;

    public bool HasItems => Items.Count > 0;
    public bool HasUpdateItems => UpdateItems.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !HasError && (IsUpdatesSelected ? !HasUpdateItems : !HasItems);
    public bool ShowLoadMoreButton => IsRemoteBrowseTab && CanLoadMore;

    public string EmptyStateTitle => ActiveTab switch
    {
        MangaDexBrowseTab.Saved => "No saved manga yet",
        MangaDexBrowseTab.Updates => "No chapter updates yet",
        MangaDexBrowseTab.Search => string.IsNullOrWhiteSpace(ActiveSearchQuery)
            ? "Search MangaDex"
            : "No matching manga found",
        _ => "No manga found"
    };

    public string EmptyStateMessage => ActiveTab switch
    {
        MangaDexBrowseTab.Saved => "Save titles from Latest, Popular, Search, or a manga's detail page for quick offline access.",
        MangaDexBrowseTab.Updates => "Save a few titles and click Check Updates to fetch recent chapter releases.",
        MangaDexBrowseTab.Search => string.IsNullOrWhiteSpace(ActiveSearchQuery)
            ? "Type a title in the search bar above and press Enter."
            : "Try a different title, status filter, or language setting.",
        _ => "Try adjusting your Chapter Languages or Content Rating in Settings -> Online Sources."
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
        if (ActiveTab != MangaDexBrowseTab.Search)
        {
            ActiveTab = MangaDexBrowseTab.Search;
            // OnActiveTabChanged triggers reload
            return;
        }

        _hasLoadedOnce = true;
        _ = LoadBrowsePageAsync(reset: true);
    }

    partial void OnActiveTabChanged(MangaDexBrowseTab value)
    {
        if (value != MangaDexBrowseTab.Updates)
        {
            CancelActiveUpdateCheck();
        }

        OnPropertyChanged(nameof(IsSavedSelected));
        OnPropertyChanged(nameof(IsUpdatesSelected));
        OnPropertyChanged(nameof(IsLatestSelected));
        OnPropertyChanged(nameof(IsPopularSelected));
        OnPropertyChanged(nameof(IsSearchSelected));
        OnPropertyChanged(nameof(IsBrowseOrSavedTab));
        OnPropertyChanged(nameof(IsRemoteBrowseTab));
        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));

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
    }

    partial void OnSelectedStatusFilterChanged(SettingsOptionItem<string> value)
    {
        if (ActiveTab == MangaDexBrowseTab.Search && _hasLoadedOnce)
        {
            _ = LoadBrowsePageAsync(reset: true);
        }
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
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
    private void SelectLatestTab() => ActiveTab = MangaDexBrowseTab.Latest;

    [RelayCommand]
    private void SelectPopularTab() => ActiveTab = MangaDexBrowseTab.Popular;

    [RelayCommand]
    private void SelectSearchTab() => ActiveTab = MangaDexBrowseTab.Search;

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

            for (int i = 0; i < savedList.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                MangaDexSavedMangaRecord saved = savedList[i];
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Checking {i + 1} / {savedList.Count}: {saved.Title}");

                try
                {
                    // Strictly inherits MangaDexApiClient's <= 4 req/s rate limit gate.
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

            UpdateCheckStatusText = errorCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} / {savedList.Count} ({errorCount} failed).")
                : string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} saved {(checkedCount == 1 ? "title" : "titles")} · {DateTimeOffset.Now:HH:mm}");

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
            }
        }
    }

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

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexSavedMangaRecord rec in savedRecords)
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

        // Load completion status per distinct manga in the cached feed.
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

        OnPropertyChanged(nameof(HasUpdateItems));
        OnPropertyChanged(nameof(ShowEmptyState));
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
            AppSettings settings = _settingsService.Current;
            IReadOnlyList<string> languages = settings.MangaDexChapterLanguages;
            IReadOnlyList<string> ratings = settings.MangaDexContentRatings;
            int offset = reset ? 0 : _nextOffset;

            MangaDexPagedResult<MangaDexManga> result = ActiveTab switch
            {
                MangaDexBrowseTab.Popular => await _apiClient.GetPopularMangaAsync(languages, ratings, PageSize, offset, ct).ConfigureAwait(true),
                MangaDexBrowseTab.Search => await _apiClient.SearchMangaAsync(ActiveSearchQuery, SelectedStatusFilter?.Value, languages, ratings, PageSize, offset, ct).ConfigureAwait(true),
                _ => await _apiClient.GetLatestMangaAsync(languages, ratings, PageSize, offset, ct).ConfigureAwait(true)
            };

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
            // Superseded by a newer tab/search/refresh request.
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

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();

        CancelActiveUpdateCheck();
    }
}
