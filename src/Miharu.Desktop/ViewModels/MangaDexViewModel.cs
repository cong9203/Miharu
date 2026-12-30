using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Unified MangaDex browse ViewModel supporting <c>Latest</c>, <c>Popular</c>, and <c>Search</c>
/// tabs, optional publication status filter, <c>Large/Small/List</c> view modes, and pagination.
/// </summary>
public sealed partial class MangaDexViewModel : SectionViewModelBase, IDisposable
{
    private const int PageSize = 24;

    private readonly IMangaDexApiClient _apiClient;
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action<MangaDexManga> _openMangaDetail;

    private CancellationTokenSource? _loadCts;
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
    private bool _isGlassTransparencyEnabled = true;

    public MangaDexViewModel(
        IMangaDexApiClient apiClient,
        MangaDexRemoteImageLoader imageLoader,
        AppSettingsService settingsService,
        ThemeService themeService,
        Action<MangaDexManga> openMangaDetail)
        : base(
            NavSection.MangaDex,
            "MangaDex",
            "Browse and read manga directly from MangaDex.")
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(openMangaDetail);

        _apiClient = apiClient;
        _imageLoader = imageLoader;
        _settingsService = settingsService;
        _themeService = themeService;
        _openMangaDetail = openMangaDetail;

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
    }

    public ObservableCollection<MangaDexCardViewModel> Items { get; } = [];
    public IReadOnlyList<SettingsOptionItem<string>> StatusFilterOptions { get; }

    public bool IsLatestSelected => ActiveTab == MangaDexBrowseTab.Latest;
    public bool IsPopularSelected => ActiveTab == MangaDexBrowseTab.Popular;
    public bool IsSearchSelected => ActiveTab == MangaDexBrowseTab.Search;

    public bool IsGridView => ViewMode != BrowseViewMode.List;
    public bool IsListView => ViewMode == BrowseViewMode.List;
    public bool IsSmallViewMode => ViewMode == BrowseViewMode.Small;
    public double GridMinItemWidth => ViewMode == BrowseViewMode.Small ? 144.0 : 196.0;
    public double GridMaxItemWidth => ViewMode == BrowseViewMode.Small ? 176.0 : 248.0;
    public double GridSpacing => ViewMode == BrowseViewMode.Small ? 12.0 : 16.0;

    public bool HasItems => Items.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowEmptyState => !IsLoading && !HasError && !HasItems;

    public string EmptyStateTitle => ActiveTab switch
    {
        MangaDexBrowseTab.Search => string.IsNullOrWhiteSpace(ActiveSearchQuery)
            ? "Search MangaDex"
            : "No matching manga found",
        _ => "No manga found"
    };

    public string EmptyStateMessage => ActiveTab switch
    {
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
            _ = LoadPageAsync(reset: true);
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
            // OnActiveTabChanged triggers LoadPageAsync(reset: true)
            return;
        }

        _hasLoadedOnce = true;
        _ = LoadPageAsync(reset: true);
    }

    partial void OnActiveTabChanged(MangaDexBrowseTab value)
    {
        OnPropertyChanged(nameof(IsLatestSelected));
        OnPropertyChanged(nameof(IsPopularSelected));
        OnPropertyChanged(nameof(IsSearchSelected));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));

        _hasLoadedOnce = true;
        _ = LoadPageAsync(reset: true);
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
            _ = LoadPageAsync(reset: true);
        }
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));
    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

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
        return LoadPageAsync(reset: true);
    }

    [RelayCommand]
    private Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || !CanLoadMore)
        {
            return Task.CompletedTask;
        }

        return LoadPageAsync(reset: false);
    }

    private async Task LoadPageAsync(bool reset)
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _loadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        if (reset)
        {
            _nextOffset = 0;
            Items.Clear();
            CanLoadMore = false;
            OnPropertyChanged(nameof(HasItems));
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

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexManga manga in result.Items)
            {
                Items.Add(new MangaDexCardViewModel(manga, _imageLoader, _openMangaDetail, isSmall));
            }

            _nextOffset = result.Offset + result.Items.Count;
            CanLoadMore = result.HasMore && result.Items.Count > 0;

            OnPropertyChanged(nameof(HasItems));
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
            CrashLogger.LogException("MangaDexViewModel.LoadPageAsync", ex);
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

        if (_hasLoadedOnce)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    _ = LoadPageAsync(reset: true);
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

        CancellationTokenSource? cts = Interlocked.Exchange(ref _loadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
