using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Library;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Library section: manages manga root folders, responsive series grid/list,
/// instant client-side search, dynamic toolbar filtering, 2-part sorting, custom shelves, and live sync.
/// </summary>
public sealed partial class LibraryViewModel : SectionViewModelBase, IDisposable
{
    public const string AllSeriesCategoryKey = LibraryCategoryHelper.AllSeriesCategoryKey;

    private readonly LibraryOrchestrator _orchestrator;
    private readonly IFolderPickerService _folderPicker;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly AppSettingsService _settingsService;
    private readonly List<SeriesCardViewModel> _allCards = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _seriesIdsByShelf = [];
    private IReadOnlyList<Shelf> _shelves = [];
    private CancellationTokenSource? _coverLoadCts;
    private Action? _metadataFilterReturnAction;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private MetadataFilter? _activeMetadataFilter;

    [ObservableProperty]
    private Shelf? _activeShelf;

    [ObservableProperty]
    private string? _selectedCategoryFolder;

    [ObservableProperty]
    private LibrarySortField _activeSortField = LibrarySortField.Title;

    [ObservableProperty]
    private SortDirection _activeSortDirection = SortDirection.Ascending;

    [ObservableProperty]
    private LibraryFilterCriteria _activeToolbarFilter = LibraryFilterCriteria.Empty;

    [ObservableProperty]
    private BrowseViewMode _currentViewMode = BrowseViewMode.Large;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _scanStatusText = string.Empty;

    [ObservableProperty]
    private bool _hasScanError;

    [ObservableProperty]
    private bool _hasRoots;

    [ObservableProperty]
    private bool _hasAnySeries;

    [ObservableProperty]
    private bool _isEmptySearch;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _seriesCountLabel = "No folders added";

    public LibraryViewModel(
        LibraryOrchestrator orchestrator,
        IFolderPickerService folderPicker,
        AsyncCoverImageLoader coverLoader,
        ThemeService themeService,
        AppSettingsService settingsService)
        : base(
            NavSection.Library,
            "Library",
            "Your local manga shelves, cleanly organized.")
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(settingsService);

        _orchestrator = orchestrator;
        _folderPicker = folderPicker;
        _coverLoader = coverLoader;
        _themeService = themeService;
        _settingsService = settingsService;

        (_activeSortField, _activeSortDirection) = MapDefaultSort(_settingsService.Current.DefaultSort);
        _currentViewMode = _settingsService.Current.BrowseViewMode;
        Batch = new SeriesBatchController(
            _orchestrator,
            SeriesCards,
            GetAvailableShelves,
            () => _seriesIdsByShelf,
            ids => BatchEditMetadataRequested?.Invoke(this, ids));
        Batch.PropertyChanged += OnBatchPropertyChanged;

        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _orchestrator.ScanStateChanged += OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
        _orchestrator.SeriesShelfMembershipChanged += OnSeriesShelfMembershipChanged;
    }

    /// <summary>
    /// Raised when the user opens a series card to view Series Details.
    /// </summary>
    public event EventHandler<Series>? SeriesOpenRequested;

    /// <summary>
    /// Raised when the user clicks the hover Read button on a series card/row.
    /// </summary>
    public event EventHandler<Series>? SeriesQuickReadRequested;

    /// <summary>
    /// Raised whenever the available Author/Tag filter options change.
    /// </summary>
    public event EventHandler? FilterOptionsChanged;

    /// <summary>
    /// Raised when the user opens the Batch Edit Metadata modal from the Batch Action Bar.
    /// </summary>
    public event EventHandler<IReadOnlyList<Guid>>? BatchEditMetadataRequested;

    public SeriesBatchController Batch { get; }

    public ObservableCollection<LibraryRootItemViewModel> LibraryRoots { get; } = [];

    public ObservableCollection<SubFolderCategoryViewModel> SubFolderCategories { get; } = [];

    public ObservableCollection<SeriesCardViewModel> SeriesCards { get; } = [];

    public bool HasScanStatus => IsScanning || !string.IsNullOrWhiteSpace(ScanStatusText);

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool HasActiveMetadataFilter => ActiveMetadataFilter is not null;

    public bool HasActiveToolbarFilter => ActiveToolbarFilter.HasActiveFilters;

    public string ActiveMetadataFilterLabel => ActiveMetadataFilter?.DisplayLabel ?? string.Empty;

    public bool HasActiveShelf => ActiveShelf is not null;

    public string ActiveShelfName => ActiveShelf?.Name ?? string.Empty;

    public MiharuIconKind ActiveShelfIconKind => ShelfIconHelper.ResolveIconKind(ActiveShelf?.IconKey);

    public bool CanToggleSelectionMode => IsShowingSeriesGrid && SeriesCards.Count > 0;

    public string EmptyShelfHeading => HasActiveShelf ? $"{ActiveShelfName} is empty" : "This shelf is empty";

    public bool HasCategoryFolders => SubFolderCategories.Count > 1;

    public bool IsGridView => CurrentViewMode != BrowseViewMode.List;

    public bool IsListView => CurrentViewMode == BrowseViewMode.List;

    public bool IsSmallView => CurrentViewMode == BrowseViewMode.Small;

    public double GridMinItemWidth => BrowseViewMetrics.GetGridMinItemWidth(CurrentViewMode);

    public double GridMaxItemWidth => BrowseViewMetrics.GetGridMaxItemWidth(CurrentViewMode);

    public double GridSpacing => BrowseViewMetrics.GetGridSpacing(CurrentViewMode);

    public bool ShowEmptyLibraryState => !HasActiveShelf && !HasRoots && !IsScanning;

    public bool ShowEmptyRootsState => !HasActiveShelf && HasRoots && !HasAnySeries && !IsScanning;

    public bool ShowEmptyShelfState => HasActiveShelf && !IsScanning && SeriesCards.Count == 0 && !HasSearchQuery && !HasActiveToolbarFilter;

    public bool IsShowingFolderGrid => !HasActiveMetadataFilter && !HasActiveShelf && !HasActiveToolbarFilter && ComputeVisibilityState().IsShowingFolderGrid;

    public bool IsShowingSeriesGrid => HasActiveShelf
        ? SeriesCards.Count > 0
        : (HasActiveMetadataFilter || HasActiveToolbarFilter)
            ? HasAnySeries && SeriesCards.Count > 0
            : ComputeVisibilityState().IsShowingSeriesGrid;

    public bool IsShowingBackToFolders => !HasActiveMetadataFilter && !HasActiveShelf && !HasActiveToolbarFilter && ComputeVisibilityState().IsShowingBackToFolders;

    public bool IsShowingDefaultHeaderTitle => !HasActiveMetadataFilter && !HasActiveShelf && !IsShowingBackToFolders;

    public string ActiveCategoryTitle =>
        SelectedCategoryFolder == AllSeriesCategoryKey
            ? "All Series"
            : SelectedCategoryFolder ?? string.Empty;

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        ApplyFilterAndSort();
    }

    partial void OnActiveMetadataFilterChanged(MetadataFilter? value)
    {
        Batch.ExitSelectionMode();
        OnPropertyChanged(nameof(HasActiveMetadataFilter));
        OnPropertyChanged(nameof(ActiveMetadataFilterLabel));
        ApplyFilterAndSort();
    }

    partial void OnActiveToolbarFilterChanged(LibraryFilterCriteria value)
    {
        OnPropertyChanged(nameof(HasActiveToolbarFilter));
        ApplyFilterAndSort();
    }

    partial void OnActiveShelfChanged(Shelf? value)
    {
        Batch.ExitSelectionMode();
        OnPropertyChanged(nameof(HasActiveShelf));
        OnPropertyChanged(nameof(ActiveShelfName));
        OnPropertyChanged(nameof(ActiveShelfIconKind));
        OnPropertyChanged(nameof(EmptyShelfHeading));
        ApplyFilterAndSort();
        FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedCategoryFolderChanged(string? value)
    {
        Batch.ExitSelectionMode();
        OnPropertyChanged(nameof(ActiveCategoryTitle));
        ApplyFilterAndSort();
        FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        bool small = value == BrowseViewMode.Small;
        foreach (SeriesCardViewModel card in _allCards)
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

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(HasScanStatus));
        OnPropertyChanged(nameof(ShowEmptyLibraryState));
        OnPropertyChanged(nameof(ShowEmptyRootsState));
        NotifyVisibilityPropertiesChanged();
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnScanStatusTextChanged(string value) => OnPropertyChanged(nameof(HasScanStatus));

    partial void OnHasRootsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyLibraryState));
        OnPropertyChanged(nameof(ShowEmptyRootsState));
        NotifyVisibilityPropertiesChanged();
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasAnySeriesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyRootsState));
        NotifyVisibilityPropertiesChanged();
    }

    partial void OnIsEmptySearchChanged(bool value) => NotifyVisibilityPropertiesChanged();

    /// <summary>
    /// Applies a freshly loaded <see cref="LibrarySnapshot"/> on the UI thread.
    /// </summary>
    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        CancelCoverLoads();
        _coverLoadCts = new CancellationTokenSource();
        CancellationToken coverCt = _coverLoadCts.Token;

        LibraryRoots.Clear();
        Dictionary<Guid, LibraryRoot> rootsById = new(snapshot.Roots.Count);
        foreach (LibraryRoot root in snapshot.Roots)
        {
            rootsById[root.Id] = root;
            Guid rootId = root.Id;
            LibraryRoots.Add(new LibraryRootItemViewModel(
                root,
                new AsyncRelayCommand(() => RemoveFolderAsync(rootId))));
        }

        HasRoots = LibraryRoots.Count > 0;

        _shelves = snapshot.Shelves;
        _seriesIdsByShelf.Clear();
        foreach (KeyValuePair<Guid, IReadOnlySet<Guid>> kvp in snapshot.SeriesIdsByShelf)
        {
            _seriesIdsByShelf[kvp.Key] = [.. kvp.Value];
        }

        bool isSmall = IsSmallView;
        _allCards.Clear();
        foreach (Series series in snapshot.Series)
        {
            snapshot.ProgressBySeries.TryGetValue(series.Id, out SeriesProgressSummary? progress);
            string? categoryFolder = ExtractCategoryFolder(series, rootsById);
            List<Guid> assignedShelves = GetShelfIdsForSeriesInternal(series.Id);
            var card = new SeriesCardViewModel(
                series,
                progress,
                _orchestrator,
                OpenSeries,
                categoryFolder,
                IsGlassTransparencyEnabled,
                QuickReadSeries,
                GetAvailableShelves,
                assignedShelves,
                isSmall,
                Batch.HandleSelectionClick);
            _allCards.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
        }

        RebuildSubFolderCategories(rootsById, coverCt);

        if (ActiveShelf is not null)
        {
            Shelf? refreshedShelf = _shelves.FirstOrDefault(s => s.Id == ActiveShelf.Id);
            ActiveShelf = refreshedShelf;
        }

        HasAnySeries = _allCards.Count > 0;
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

    public void ApplyToolbarFilter(LibraryFilterCriteria criteria)
    {
        ActiveToolbarFilter = criteria ?? LibraryFilterCriteria.Empty;
    }

    [RelayCommand]
    public void ResetToolbarFilter()
    {
        if (ActiveToolbarFilter.HasActiveFilters)
        {
            ActiveToolbarFilter = LibraryFilterCriteria.Empty;
        }
    }

    public IReadOnlyList<string> GetFilterAuthorOptions()
    {
        IEnumerable<SeriesCardViewModel> scope = GetActiveFilterScopeCards();
        return LibraryFilterCriteria.ExtractDistinctTokens(scope.Select(static c => c.Author));
    }

    public IReadOnlyList<string> GetFilterTagOptions()
    {
        IEnumerable<SeriesCardViewModel> scope = GetActiveFilterScopeCards();
        return LibraryFilterCriteria.ExtractDistinctTokens(scope.Select(static c => c.Tags));
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        string? folderPath = await _folderPicker.PickFolderAsync("Select Manga Library Folder").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        await _orchestrator.AddRootAndScanAsync(folderPath).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RemoveFolderAsync(Guid rootId) => _orchestrator.RemoveRootAsync(rootId);

    [RelayCommand(CanExecute = nameof(CanRefreshLibrary))]
    private Task RefreshLibraryAsync() => _orchestrator.RescanAllAsync();

    private bool CanRefreshLibrary() => HasRoots && !IsScanning;

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void OpenCategory(SubFolderCategoryViewModel? category)
    {
        if (category is null)
        {
            return;
        }

        SelectedCategoryFolder = category.CategoryKey;
    }

    [RelayCommand]
    private void BackToFolders() => SelectedCategoryFolder = null;

    public void SelectShelf(Shelf shelf)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        _metadataFilterReturnAction = null;
        if (ActiveMetadataFilter is not null)
        {
            ActiveMetadataFilter = null;
        }

        SelectedCategoryFolder = null;
        ActiveShelf = shelf;
    }

    public void ClearShelfSelection()
    {
        if (ActiveShelf is not null)
        {
            ActiveShelf = null;
        }
    }

    public IReadOnlyList<Shelf> GetShelvesForSeries(Guid seriesId)
    {
        if (_shelves.Count == 0 || _seriesIdsByShelf.Count == 0)
        {
            return [];
        }

        var result = new List<Shelf>();
        foreach (Shelf shelf in _shelves)
        {
            if (_seriesIdsByShelf.TryGetValue(shelf.Id, out HashSet<Guid>? memberIds) &&
                memberIds.Contains(seriesId))
            {
                result.Add(shelf);
            }
        }

        return result;
    }

    public Task<bool> ToggleSeriesInShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) =>
        _orchestrator.ToggleSeriesInShelfAsync(shelfId, seriesId, cancellationToken);

    public void ApplyMetadataFilter(MetadataFilter filter, Action? returnAction)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _metadataFilterReturnAction = returnAction;
        ActiveShelf = null;
        SearchQuery = string.Empty;
        ActiveMetadataFilter = filter;
    }

    public void ClearMetadataFilterSilent()
    {
        _metadataFilterReturnAction = null;
        if (ActiveMetadataFilter is not null)
        {
            ActiveMetadataFilter = null;
        }
    }

    [RelayCommand]
    private void NavigateBackFromMetadataFilter()
    {
        Action? returnAction = _metadataFilterReturnAction;
        _metadataFilterReturnAction = null;
        ActiveMetadataFilter = null;
        returnAction?.Invoke();
    }

    [RelayCommand]
    private void ClearMetadataFilter()
    {
        _metadataFilterReturnAction = null;
        ActiveMetadataFilter = null;
    }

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

    private IReadOnlyList<Shelf> GetAvailableShelves() => _shelves;

    private List<Guid> GetShelfIdsForSeriesInternal(Guid seriesId)
    {
        var ids = new List<Guid>();
        foreach (Shelf shelf in _shelves)
        {
            if (_seriesIdsByShelf.TryGetValue(shelf.Id, out HashSet<Guid>? memberIds) &&
                memberIds.Contains(seriesId))
            {
                ids.Add(shelf.Id);
            }
        }

        return ids;
    }

    public void Dispose()
    {
        Batch.PropertyChanged -= OnBatchPropertyChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        _orchestrator.SeriesShelfMembershipChanged -= OnSeriesShelfMembershipChanged;
        CancelCoverLoads();
    }

    private IEnumerable<SeriesCardViewModel> GetActiveFilterScopeCards()
    {
        if (ActiveShelf is { } activeShelf)
        {
            return _seriesIdsByShelf.TryGetValue(activeShelf.Id, out HashSet<Guid>? memberIds) && memberIds.Count > 0
                ? _allCards.Where(card => memberIds.Contains(card.SeriesId))
                : [];
        }

        if (ActiveMetadataFilter is { } metadataFilter)
        {
            return _allCards.Where(card => metadataFilter.Matches(card.Series));
        }

        if (HasCategoryFolders &&
            !string.IsNullOrEmpty(SelectedCategoryFolder) &&
            !string.Equals(SelectedCategoryFolder, AllSeriesCategoryKey, StringComparison.Ordinal))
        {
            return _allCards.Where(card => LibraryCategoryHelper.MatchesCategory(card.CategoryFolder, SelectedCategoryFolder, string.Empty));
        }

        return _allCards;
    }

    private void ApplyFilterAndSort()
    {
        string query = (SearchQuery ?? string.Empty).Trim();
        MetadataFilter? activeFilter = ActiveMetadataFilter;
        LibraryFilterCriteria toolbarFilter = ActiveToolbarFilter;
        Shelf? activeShelf = ActiveShelf;

        IEnumerable<SeriesCardViewModel> filtered;
        if (activeShelf is not null)
        {
            if (_seriesIdsByShelf.TryGetValue(activeShelf.Id, out HashSet<Guid>? memberIds) && memberIds.Count > 0)
            {
                filtered = _allCards.Where(card =>
                    memberIds.Contains(card.SeriesId) &&
                    (string.IsNullOrEmpty(query) || MatchesSearch(card, query)));
            }
            else
            {
                filtered = [];
            }
        }
        else if (activeFilter is not null)
        {
            filtered = _allCards.Where(card =>
                activeFilter.Matches(card.Series) &&
                (string.IsNullOrEmpty(query) || MatchesSearch(card, query)));
        }
        else if (toolbarFilter.HasActiveFilters)
        {
            filtered = _allCards.Where(card =>
                (string.IsNullOrEmpty(query) || MatchesSearch(card, query)) &&
                (!HasCategoryFolders ||
                 string.IsNullOrEmpty(SelectedCategoryFolder) ||
                 LibraryCategoryHelper.MatchesCategory(card.CategoryFolder, SelectedCategoryFolder, query)));
        }
        else
        {
            filtered = _allCards.Where(card =>
                (!string.IsNullOrEmpty(query) && MatchesSearch(card, query)) ||
                (string.IsNullOrEmpty(query) &&
                 (!HasCategoryFolders || LibraryCategoryHelper.MatchesCategory(card.CategoryFolder, SelectedCategoryFolder, query))));
        }

        if (toolbarFilter.HasActiveFilters)
        {
            filtered = filtered.Where(card => toolbarFilter.Matches(card.Author, card.Tags, card.ReadingStatus));
        }

        IEnumerable<SeriesCardViewModel> ordered = BrowseSortHelper.SortLibrary(
            filtered,
            ActiveSortField,
            ActiveSortDirection,
            static c => c.SortTitle,
            static c => c.Title,
            static c => c.CreatedAtUtc,
            static c => c.LastReadAtUtc);

        SeriesCards.Clear();
        foreach (SeriesCardViewModel card in ordered)
        {
            SeriesCards.Add(card);
        }

        Batch.SyncAfterListChange();

        IsEmptySearch = activeShelf is not null
            ? (!string.IsNullOrEmpty(query) || toolbarFilter.HasActiveFilters) && SeriesCards.Count == 0
            : HasAnySeries && (!string.IsNullOrEmpty(query) || activeFilter is not null || toolbarFilter.HasActiveFilters) && SeriesCards.Count == 0;
        NotifyVisibilityPropertiesChanged();
        UpdateSeriesCountLabel(query);
    }

    private void RebuildSubFolderCategories(IReadOnlyDictionary<Guid, LibraryRoot> rootsById, CancellationToken coverCt)
    {
        SubFolderCategories.Clear();

        List<IGrouping<string, SeriesCardViewModel>> groups = _allCards
            .Where(static c => !string.IsNullOrWhiteSpace(c.CategoryFolder))
            .GroupBy(static c => c.CategoryFolder!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static g => g.Key, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count > 0)
        {
            string[] allRootPaths = rootsById.Values
                .Select(static r => r.Path)
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var allCategory = new SubFolderCategoryViewModel(
                name: "All Series",
                categoryKey: AllSeriesCategoryKey,
                isAllSeries: true,
                seriesCount: _allCards.Count,
                isGlassTransparencyEnabled: IsGlassTransparencyEnabled,
                openCategory: OpenCategory);
            SubFolderCategories.Add(allCategory);
            _ = allCategory.LoadTotalSizeAsync(allRootPaths, coverCt);

            foreach (IGrouping<string, SeriesCardViewModel> group in groups)
            {
                List<SeriesCardViewModel> orderedMembers = group
                    .OrderBy(static c => c.SortTitle, NaturalStringComparer.OrdinalIgnoreCase)
                    .ToList();

                string[] categoryDirs = orderedMembers
                    .Select(m => rootsById.TryGetValue(m.Series.LibraryRootId, out LibraryRoot? root)
                        ? Path.Combine(root.Path, group.Key)
                        : null)
                    .Where(static p => !string.IsNullOrWhiteSpace(p))
                    .Cast<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var category = new SubFolderCategoryViewModel(
                    name: group.Key,
                    categoryKey: group.Key,
                    isAllSeries: false,
                    seriesCount: orderedMembers.Count,
                    isGlassTransparencyEnabled: IsGlassTransparencyEnabled,
                    openCategory: OpenCategory);
                SubFolderCategories.Add(category);
                _ = category.LoadTotalSizeAsync(categoryDirs, coverCt);
            }
        }

        if (SelectedCategoryFolder is not null &&
            !string.Equals(SelectedCategoryFolder, AllSeriesCategoryKey, StringComparison.Ordinal) &&
            !groups.Any(g => string.Equals(g.Key, SelectedCategoryFolder, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedCategoryFolder = null;
        }

        NotifyVisibilityPropertiesChanged();
    }

    private LibraryVisibilityState ComputeVisibilityState() =>
        LibraryCategoryHelper.ComputeVisibilityState(
            hasAnySeries: HasAnySeries,
            categoryCount: SubFolderCategories.Count,
            selectedCategoryFolder: SelectedCategoryFolder,
            searchQuery: SearchQuery,
            isEmptySearch: IsEmptySearch);

    private void NotifyVisibilityPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasCategoryFolders));
        OnPropertyChanged(nameof(ShowEmptyLibraryState));
        OnPropertyChanged(nameof(ShowEmptyRootsState));
        OnPropertyChanged(nameof(ShowEmptyShelfState));
        OnPropertyChanged(nameof(IsShowingFolderGrid));
        OnPropertyChanged(nameof(IsShowingSeriesGrid));
        OnPropertyChanged(nameof(IsShowingBackToFolders));
        OnPropertyChanged(nameof(IsShowingDefaultHeaderTitle));
        OnPropertyChanged(nameof(CanToggleSelectionMode));
    }

    private void OnBatchPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SeriesBatchController.IsSelectionMode) or nameof(SeriesBatchController.SelectToggleLabel))
        {
            OnPropertyChanged(nameof(CanToggleSelectionMode));
        }
    }

    private static string? ExtractCategoryFolder(Series series, IReadOnlyDictionary<Guid, LibraryRoot> rootsById)
    {
        rootsById.TryGetValue(series.LibraryRootId, out LibraryRoot? root);
        return LibraryCategoryHelper.ExtractCategoryFolder(root?.Path, series.ExternalId);
    }

    private void UpdateSeriesCountLabel(string query)
    {
        if (ActiveShelf is not null)
        {
            int shelfTotal = _seriesIdsByShelf.TryGetValue(ActiveShelf.Id, out HashSet<Guid>? members)
                ? _allCards.Count(c => members.Contains(c.SeriesId))
                : 0;
            SeriesCountLabel = !string.IsNullOrEmpty(query) || HasActiveToolbarFilter
                ? $"{SeriesCards.Count} of {shelfTotal} series"
                : $"{shelfTotal} series";
            return;
        }

        if (!HasRoots)
        {
            SeriesCountLabel = "No folders added";
            return;
        }

        if (_allCards.Count == 0)
        {
            SeriesCountLabel = "0 series";
            return;
        }

        if (HasActiveMetadataFilter)
        {
            SeriesCountLabel = $"{SeriesCards.Count} series";
            return;
        }

        if (!string.IsNullOrEmpty(query) || HasActiveToolbarFilter)
        {
            SeriesCountLabel = $"{SeriesCards.Count} of {_allCards.Count} series";
            return;
        }

        if (IsShowingFolderGrid)
        {
            int folderCount = Math.Max(0, SubFolderCategories.Count - 1);
            SeriesCountLabel = $"{folderCount} {(folderCount == 1 ? "folder" : "folders")} · {_allCards.Count} series";
            return;
        }

        if (IsShowingBackToFolders &&
            !string.Equals(SelectedCategoryFolder, AllSeriesCategoryKey, StringComparison.Ordinal))
        {
            SeriesCountLabel = $"{SeriesCards.Count} series in {SelectedCategoryFolder}";
            return;
        }

        SeriesCountLabel = $"{_allCards.Count} series";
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

    private static (LibrarySortField Field, SortDirection Direction) MapDefaultSort(LibrarySortOption option) => option switch
    {
        LibrarySortOption.RecentlyAdded => (LibrarySortField.RecentlyAdded, SortDirection.Descending),
        LibrarySortOption.RecentlyRead => (LibrarySortField.RecentlyRead, SortDirection.Descending),
        _ => (LibrarySortField.Title, SortDirection.Ascending)
    };

    private void OnScanStateChanged(object? sender, LibraryScanStateChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsScanning = e.IsScanning;
            ScanStatusText = e.StatusText;
            HasScanError = !e.IsScanning &&
                           !string.IsNullOrWhiteSpace(e.StatusText) &&
                           e.StatusText.Contains("fail", StringComparison.OrdinalIgnoreCase);
        });
    }

    private void OnSeriesFavoriteChanged(object? sender, SeriesFavoriteChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (SeriesCardViewModel card in _allCards)
            {
                if (card.SeriesId == e.SeriesId)
                {
                    card.SyncFavoriteState(e.IsFavorite);
                    break;
                }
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

            foreach (SeriesCardViewModel card in _allCards)
            {
                if (card.SeriesId == e.SeriesId)
                {
                    card.SyncShelfMembership(e.ShelfId, e.IsMember);
                    break;
                }
            }

            if (ActiveShelf is { } activeShelf && activeShelf.Id == e.ShelfId)
            {
                ApplyFilterAndSort();
                FilterOptionsChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            bool enabled = _themeService.IsGlassTransparencyEnabled;
            IsGlassTransparencyEnabled = enabled;

            foreach (SeriesCardViewModel card in _allCards)
            {
                card.IsGlassTransparencyEnabled = enabled;
            }

            foreach (SubFolderCategoryViewModel category in SubFolderCategories)
            {
                category.IsGlassTransparencyEnabled = enabled;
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
