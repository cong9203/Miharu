using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Favorites shelf, reusing <see cref="SeriesCardViewModel"/>
/// with full search, toolbar filtering, 2-part sorting, Large/Small/List view modes, and live SQLite sync.
/// </summary>
public sealed partial class FavoritesViewModel : SectionViewModelBase, IDisposable
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly AppSettingsService _settingsService;
    private readonly Action _navigateToLibrary;
    private readonly Dictionary<Guid, Series> _seriesLookup = [];
    private readonly Dictionary<Guid, SeriesProgressSummary> _progressLookup = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _seriesIdsByShelf = [];
    private readonly List<SeriesCardViewModel> _allFavoriteCards = [];
    private IReadOnlyList<Shelf> _shelves = [];
    private CancellationTokenSource? _coverLoadCts;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private LibraryFilterCriteria _activeToolbarFilter = LibraryFilterCriteria.Empty;

    [ObservableProperty]
    private LibrarySortField _activeSortField = LibrarySortField.Title;

    [ObservableProperty]
    private SortDirection _activeSortDirection = SortDirection.Ascending;

    [ObservableProperty]
    private BrowseViewMode _currentViewMode = BrowseViewMode.Large;

    [ObservableProperty]
    private bool _hasFavorites;

    [ObservableProperty]
    private bool _isEmptyFilter;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _favoritesCountLabel = "No favorites yet";

    public FavoritesViewModel(
        LibraryOrchestrator orchestrator,
        AsyncCoverImageLoader coverLoader,
        ThemeService themeService,
        AppSettingsService settingsService,
        Action navigateToLibrary)
        : base(
            NavSection.Favorites,
            "Favorites",
            "Quick access to your bookmarked series.")
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(navigateToLibrary);

        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _themeService = themeService;
        _settingsService = settingsService;
        _navigateToLibrary = navigateToLibrary;

        _currentViewMode = _settingsService.Current.BrowseViewMode;
        Batch = new SeriesBatchController(
            _orchestrator,
            FavoriteCards,
            GetAvailableShelves,
            () => _seriesIdsByShelf,
            ids => BatchEditMetadataRequested?.Invoke(this, ids));
        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
        _orchestrator.SeriesShelfMembershipChanged += OnSeriesShelfMembershipChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
    }

    public event EventHandler<Series>? SeriesOpenRequested;

    public event EventHandler<Series>? SeriesQuickReadRequested;

    public event EventHandler? FilterOptionsChanged;

    public event EventHandler<IReadOnlyList<Guid>>? BatchEditMetadataRequested;

    public SeriesBatchController Batch { get; }

    public ObservableCollection<SeriesCardViewModel> FavoriteCards { get; } = [];

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;

    public bool IsEmpty => _allFavoriteCards.Count == 0;

    public bool ShowCards => HasFavorites;

    public bool CanToggleSelectionMode => HasFavorites;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;

    public bool IsListView => CurrentViewMode == BrowseViewMode.List;

    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;

    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);

    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);

    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        ApplyFilterAndSort();
    }

    partial void OnActiveToolbarFilterChanged(LibraryFilterCriteria value)
    {
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        ApplyFilterAndSort();
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        bool small = value == BrowseViewMode.Small;
        foreach (SeriesCardViewModel card in _allFavoriteCards)
        {
            card.IsSmallView = small;
        }

        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsSmallView));
        OnPropertyChanged(nameof(GridMinItemWidth));
        OnPropertyChanged(nameof(GridMaxItemWidth));
        OnPropertyChanged(nameof(GridSpacing));
    }

    partial void OnHasFavoritesChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowCards));
        OnPropertyChanged(nameof(CanToggleSelectionMode));
    }

    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        CancelCoverLoads();
        _coverLoadCts = new CancellationTokenSource();
        CancellationToken coverCt = _coverLoadCts.Token;

        _seriesLookup.Clear();
        _progressLookup.Clear();
        foreach (Series series in snapshot.Series)
        {
            _seriesLookup[series.Id] = series;
        }

        foreach (KeyValuePair<Guid, SeriesProgressSummary> kvp in snapshot.ProgressBySeries)
        {
            _progressLookup[kvp.Key] = kvp.Value;
        }

        _shelves = snapshot.Shelves;
        _seriesIdsByShelf.Clear();
        foreach (KeyValuePair<Guid, IReadOnlySet<Guid>> kvp in snapshot.SeriesIdsByShelf)
        {
            _seriesIdsByShelf[kvp.Key] = [.. kvp.Value];
        }

        bool isSmall = IsSmallView;
        _allFavoriteCards.Clear();
        foreach (Series series in snapshot.Series.Where(static s => s.IsFavorite))
        {
            _progressLookup.TryGetValue(series.Id, out SeriesProgressSummary? progress);
            var card = new SeriesCardViewModel(
                series,
                progress,
                _orchestrator,
                OpenSeries,
                isGlassTransparencyEnabled: _themeService.IsGlassTransparencyEnabled,
                quickReadSeries: QuickReadSeries,
                getAvailableShelves: GetAvailableShelves,
                initialShelfIds: GetShelfIdsForSeriesInternal(series.Id),
                isSmallView: isSmall,
                selectionClicked: Batch.HandleSelectionClick);
            _allFavoriteCards.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
        }

        ApplyFilterAndSort();
        FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSort(LibrarySortField field, SortDirection direction)
    {
        if (ActiveSortField == field && ActiveSortDirection == direction)
        {
            return;
        }

        ActiveSortField = field;
        ActiveSortDirection = direction;
        ApplyFilterAndSort();
    }

    public void SetViewMode(BrowseViewMode mode)
    {
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
        }
    }

    public void ApplyToolbarFilter(LibraryFilterCriteria criteria) =>
        ActiveToolbarFilter = criteria ?? LibraryFilterCriteria.Empty;

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = LibraryFilterCriteria.Empty;
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    public IReadOnlyList<string> GetFilterAuthorOptions() =>
        LibraryFilterCriteria.ExtractDistinctTokens(_allFavoriteCards.Select(static c => c.Author));

    public IReadOnlyList<string> GetFilterTagOptions() =>
        LibraryFilterCriteria.ExtractDistinctTokens(_allFavoriteCards.Select(static c => c.Tags));

    [RelayCommand]
    private void OpenSeries(SeriesCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        SeriesOpenRequested?.Invoke(this, card.Series);
    }

    private void QuickReadSeries(SeriesCardViewModel card) =>
        SeriesQuickReadRequested?.Invoke(this, card.Series);

    [RelayCommand]
    private void GoToLibrary() => _navigateToLibrary();

    public void Dispose()
    {
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        _orchestrator.SeriesShelfMembershipChanged -= OnSeriesShelfMembershipChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        CancelCoverLoads();
    }

    private IReadOnlyList<Shelf> GetAvailableShelves() => _shelves;

    private List<Guid> GetShelfIdsForSeriesInternal(Guid seriesId)
    {
        var ids = new List<Guid>();
        foreach (Shelf shelf in _shelves)
        {
            if (_seriesIdsByShelf.TryGetValue(shelf.Id, out HashSet<Guid>? members) && members.Contains(seriesId))
            {
                ids.Add(shelf.Id);
            }
        }

        return ids;
    }

    private void ApplyFilterAndSort()
    {
        string query = (SearchQuery ?? string.Empty).Trim();
        LibraryFilterCriteria filter = ActiveToolbarFilter;

        IEnumerable<SeriesCardViewModel> filtered = _allFavoriteCards;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(card => MatchesSearch(card, query));
        }

        if (filter.HasActiveFilters)
        {
            filtered = filtered.Where(card => filter.Matches(card.Author, card.Tags, card.ReadingStatus));
        }

        IEnumerable<SeriesCardViewModel> ordered = BrowseSortHelper.SortLibrary(
            filtered,
            ActiveSortField,
            ActiveSortDirection,
            static c => c.SortTitle,
            static c => c.Title,
            static c => c.CreatedAtUtc,
            static c => c.LastReadAtUtc);

        FavoriteCards.Clear();
        foreach (SeriesCardViewModel card in ordered)
        {
            FavoriteCards.Add(card);
        }

        Batch.SyncAfterListChange();

        UpdateCountState(query);
    }

    private void OnSeriesFavoriteChanged(object? sender, SeriesFavoriteChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_seriesLookup.TryGetValue(e.SeriesId, out Series? existingSeries))
            {
                _seriesLookup[e.SeriesId] = existingSeries with { IsFavorite = e.IsFavorite };
            }

            SeriesCardViewModel? existingCard = _allFavoriteCards.FirstOrDefault(c => c.SeriesId == e.SeriesId);
            if (!e.IsFavorite)
            {
                if (existingCard is not null)
                {
                    _allFavoriteCards.Remove(existingCard);
                    ApplyFilterAndSort();
                    FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
                }

                return;
            }

            if (existingCard is not null)
            {
                existingCard.SyncFavoriteState(true);
                return;
            }

            if (_seriesLookup.TryGetValue(e.SeriesId, out Series? addedSeries))
            {
                _progressLookup.TryGetValue(e.SeriesId, out SeriesProgressSummary? progress);
                var card = new SeriesCardViewModel(
                    addedSeries,
                    progress,
                    _orchestrator,
                    OpenSeries,
                    isGlassTransparencyEnabled: _themeService.IsGlassTransparencyEnabled,
                    quickReadSeries: QuickReadSeries,
                    getAvailableShelves: GetAvailableShelves,
                    initialShelfIds: GetShelfIdsForSeriesInternal(addedSeries.Id),
                    isSmallView: IsSmallView,
                    selectionClicked: Batch.HandleSelectionClick);

                _allFavoriteCards.Add(card);
                CancellationToken coverCt = _coverLoadCts?.Token ?? CancellationToken.None;
                _ = card.LoadCoverAsync(_coverLoader, coverCt);
                ApplyFilterAndSort();
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnSeriesShelfMembershipChanged(object? sender, SeriesShelfMembershipChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_seriesIdsByShelf.TryGetValue(e.ShelfId, out HashSet<Guid>? members))
            {
                members = [];
                _seriesIdsByShelf[e.ShelfId] = members;
            }

            if (e.IsMember)
            {
                members.Add(e.SeriesId);
            }
            else
            {
                members.Remove(e.SeriesId);
            }

            foreach (SeriesCardViewModel card in _allFavoriteCards)
            {
                if (card.SeriesId == e.SeriesId)
                {
                    card.SyncShelfMembership(e.ShelfId, e.IsMember);
                    break;
                }
            }
        });
    }

    private void UpdateCountState(string query)
    {
        HasFavorites = FavoriteCards.Count > 0;
        IsEmptyFilter = _allFavoriteCards.Count > 0 && FavoriteCards.Count == 0 && (!string.IsNullOrEmpty(query) || HasActiveToolbarFilter);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowCards));

        if (_allFavoriteCards.Count == 0)
        {
            FavoritesCountLabel = "No favorites yet";
        }
        else if (!string.IsNullOrEmpty(query) || HasActiveToolbarFilter)
        {
            FavoritesCountLabel = $"{FavoriteCards.Count} of {_allFavoriteCards.Count} favorited series";
        }
        else
        {
            FavoritesCountLabel = _allFavoriteCards.Count == 1
                ? "1 favorited series"
                : $"{_allFavoriteCards.Count} favorited series";
        }
    }

    private static bool MatchesSearch(SeriesCardViewModel card, string query) =>
        ContainsIgnoreCase(card.Title, query) ||
        ContainsIgnoreCase(card.SeriesName, query) ||
        ContainsIgnoreCase(card.Author, query) ||
        ContainsIgnoreCase(card.Tags, query) ||
        ContainsIgnoreCase(card.Characters, query) ||
        (card.Year.HasValue && card.Year.Value.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsIgnoreCase(string? source, string value) =>
        !string.IsNullOrEmpty(source) && source.Contains(value, StringComparison.OrdinalIgnoreCase);

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            bool enabled = _themeService.IsGlassTransparencyEnabled;
            IsGlassTransparencyEnabled = enabled;
            foreach (SeriesCardViewModel card in _allFavoriteCards)
            {
                card.IsGlassTransparencyEnabled = enabled;
            }
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (CurrentViewMode != settings.BrowseViewMode)
            {
                CurrentViewMode = settings.BrowseViewMode;
            }
        });
    }

    private void CancelCoverLoads()
    {
        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;
    }
}
