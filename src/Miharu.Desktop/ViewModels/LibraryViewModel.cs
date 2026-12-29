using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Library;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Library section: manages manga root folders, responsive series grid,
/// instant client-side search and sorting, and non-blocking scan/cover status indicators.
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
    private IReadOnlyList<Shelf> _shelves = [];
    private IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> _seriesIdsByShelf = new Dictionary<Guid, IReadOnlySet<Guid>>();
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
    private LibrarySortOptionItem _selectedSortOption;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _scanStatusText = string.Empty;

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

        SortOptions =
        [
            new LibrarySortOptionItem(LibrarySortOption.TitleAscending, "Title (A–Z)"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyAdded, "Recently Added"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyRead, "Recently Read")
        ];
        _selectedSortOption = FindSortOption(_settingsService.Current.DefaultSort);

        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _orchestrator.ScanStateChanged += OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
    }

    /// <summary>
    /// Raised when the user opens a series card to view Series Details.
    /// </summary>
    public event EventHandler<Series>? SeriesOpenRequested;

    public IReadOnlyList<LibrarySortOptionItem> SortOptions { get; }

    public ObservableCollection<LibraryRootItemViewModel> LibraryRoots { get; } = [];

    public ObservableCollection<SubFolderCategoryViewModel> SubFolderCategories { get; } = [];

    public ObservableCollection<SeriesCardViewModel> SeriesCards { get; } = [];

    public bool HasScanStatus => IsScanning || !string.IsNullOrWhiteSpace(ScanStatusText);

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool HasActiveMetadataFilter => ActiveMetadataFilter is not null;

    public string ActiveMetadataFilterLabel => ActiveMetadataFilter?.DisplayLabel ?? string.Empty;

    public bool HasActiveShelf => ActiveShelf is not null;

    public string ActiveShelfName => ActiveShelf?.Name ?? string.Empty;

    public string EmptyShelfHeading => HasActiveShelf ? $"{ActiveShelfName} is empty" : "This shelf is empty";

    public bool HasCategoryFolders => SubFolderCategories.Count > 1;

    public bool ShowEmptyLibraryState => !HasActiveShelf && !HasRoots && !IsScanning;

    public bool ShowEmptyRootsState => !HasActiveShelf && HasRoots && !HasAnySeries && !IsScanning;

    public bool ShowEmptyShelfState => HasActiveShelf && !IsScanning && SeriesCards.Count == 0 && !HasSearchQuery;

    public bool IsShowingFolderGrid => !HasActiveMetadataFilter && !HasActiveShelf && ComputeVisibilityState().IsShowingFolderGrid;

    public bool IsShowingSeriesGrid => HasActiveShelf
        ? SeriesCards.Count > 0
        : HasActiveMetadataFilter
            ? HasAnySeries && SeriesCards.Count > 0
            : ComputeVisibilityState().IsShowingSeriesGrid;

    public bool IsShowingBackToFolders => !HasActiveMetadataFilter && !HasActiveShelf && ComputeVisibilityState().IsShowingBackToFolders;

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
        OnPropertyChanged(nameof(HasActiveMetadataFilter));
        OnPropertyChanged(nameof(ActiveMetadataFilterLabel));
        ApplyFilterAndSort();
    }

    partial void OnActiveShelfChanged(Shelf? value)
    {
        OnPropertyChanged(nameof(HasActiveShelf));
        OnPropertyChanged(nameof(ActiveShelfName));
        OnPropertyChanged(nameof(EmptyShelfHeading));
        ApplyFilterAndSort();
    }

    partial void OnSelectedCategoryFolderChanged(string? value)
    {
        OnPropertyChanged(nameof(ActiveCategoryTitle));
        ApplyFilterAndSort();
    }

    partial void OnSelectedSortOptionChanged(LibrarySortOptionItem value)
    {
        ApplyFilterAndSort();
    }

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(HasScanStatus));
        OnPropertyChanged(nameof(ShowEmptyLibraryState));
        OnPropertyChanged(nameof(ShowEmptyRootsState));
        NotifyVisibilityPropertiesChanged();
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnScanStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasScanStatus));
    }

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

    partial void OnIsEmptySearchChanged(bool value)
    {
        NotifyVisibilityPropertiesChanged();
    }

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

        _allCards.Clear();
        foreach (Series series in snapshot.Series)
        {
            snapshot.ProgressBySeries.TryGetValue(series.Id, out SeriesProgressSummary? progress);
            string? categoryFolder = ExtractCategoryFolder(series, rootsById);
            var card = new SeriesCardViewModel(
                series,
                progress,
                _orchestrator,
                OpenSeries,
                categoryFolder,
                IsGlassTransparencyEnabled);
            _allCards.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
        }

        RebuildSubFolderCategories(rootsById, coverCt);

        _shelves = snapshot.Shelves;
        _seriesIdsByShelf = snapshot.SeriesIdsByShelf;

        if (ActiveShelf is not null)
        {
            Shelf? refreshedShelf = _shelves.FirstOrDefault(s => s.Id == ActiveShelf.Id);
            ActiveShelf = refreshedShelf;
        }

        HasAnySeries = _allCards.Count > 0;
        ApplyFilterAndSort();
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

    /// <summary>
    /// Filters the Library view strictly to series assigned to the selected custom shelf.
    /// </summary>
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

    /// <summary>
    /// Clears the active custom shelf filter and returns to the full local Library view.
    /// </summary>
    public void ClearShelfSelection()
    {
        if (ActiveShelf is not null)
        {
            ActiveShelf = null;
        }
    }

    /// <summary>
    /// Returns all custom shelves that currently contain the specified series (ready for card actions in Brief #17).
    /// </summary>
    public IReadOnlyList<Shelf> GetShelvesForSeries(Guid seriesId)
    {
        if (_shelves.Count == 0 || _seriesIdsByShelf.Count == 0)
        {
            return [];
        }

        var result = new List<Shelf>();
        foreach (Shelf shelf in _shelves)
        {
            if (_seriesIdsByShelf.TryGetValue(shelf.Id, out IReadOnlySet<Guid>? memberIds) &&
                memberIds.Contains(seriesId))
            {
                result.Add(shelf);
            }
        }

        return result;
    }

    /// <summary>
    /// Toggles membership of a series in a custom shelf off the UI thread (ready for card actions in Brief #17).
    /// </summary>
    public Task<bool> ToggleSeriesInShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) =>
        _orchestrator.ToggleSeriesInShelfAsync(shelfId, seriesId, cancellationToken);

    /// <summary>
    /// Applies an active metadata filter clicked from Series Details and displays all matching local titles.
    /// </summary>
    public void ApplyMetadataFilter(MetadataFilter filter, Action? returnAction)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _metadataFilterReturnAction = returnAction;
        ActiveShelf = null;
        SearchQuery = string.Empty;
        ActiveMetadataFilter = filter;
    }

    /// <summary>
    /// Clears any active metadata filter without invoking the return callback (e.g., when switching tabs).
    /// </summary>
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

    public void Dispose()
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        CancelCoverLoads();
    }

    private void ApplyFilterAndSort()
    {
        string query = (SearchQuery ?? string.Empty).Trim();
        MetadataFilter? activeFilter = ActiveMetadataFilter;
        Shelf? activeShelf = ActiveShelf;

        IEnumerable<SeriesCardViewModel> filtered;
        if (activeShelf is not null)
        {
            if (_seriesIdsByShelf.TryGetValue(activeShelf.Id, out IReadOnlySet<Guid>? memberIds) && memberIds.Count > 0)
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
        else
        {
            filtered = _allCards.Where(card =>
                (!string.IsNullOrEmpty(query) && MatchesSearch(card, query)) ||
                (string.IsNullOrEmpty(query) &&
                 (!HasCategoryFolders || LibraryCategoryHelper.MatchesCategory(card.CategoryFolder, SelectedCategoryFolder, query))));
        }

        LibrarySortOption sortMode = SelectedSortOption?.Value ?? LibrarySortOption.TitleAscending;
        IEnumerable<SeriesCardViewModel> ordered = sortMode switch
        {
            LibrarySortOption.RecentlyAdded => filtered
                .OrderByDescending(static c => c.CreatedAtUtc)
                .ThenBy(static c => c.SortTitle, NaturalStringComparer.OrdinalIgnoreCase),
            LibrarySortOption.RecentlyRead => filtered
                .OrderByDescending(static c => c.LastReadAtUtc.HasValue)
                .ThenByDescending(static c => c.LastReadAtUtc ?? DateTimeOffset.MinValue)
                .ThenBy(static c => c.SortTitle, NaturalStringComparer.OrdinalIgnoreCase),
            _ => filtered
                .OrderBy(static c => c.SortTitle, NaturalStringComparer.OrdinalIgnoreCase)
                .ThenBy(static c => c.Title, NaturalStringComparer.OrdinalIgnoreCase)
        };

        SeriesCards.Clear();
        foreach (SeriesCardViewModel card in ordered)
        {
            SeriesCards.Add(card);
        }

        IsEmptySearch = activeShelf is not null
            ? !string.IsNullOrEmpty(query) && SeriesCards.Count == 0
            : HasAnySeries && (!string.IsNullOrEmpty(query) || activeFilter is not null) && SeriesCards.Count == 0;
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
            int shelfTotal = _seriesIdsByShelf.TryGetValue(ActiveShelf.Id, out IReadOnlySet<Guid>? members)
                ? _allCards.Count(c => members.Contains(c.SeriesId))
                : 0;
            SeriesCountLabel = !string.IsNullOrEmpty(query)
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

        if (!string.IsNullOrEmpty(query))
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

    private void OnScanStateChanged(object? sender, LibraryScanStateChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsScanning = e.IsScanning;
            ScanStatusText = e.StatusText;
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

    private LibrarySortOptionItem FindSortOption(LibrarySortOption option) =>
        SortOptions.FirstOrDefault(item => item.Value == option) ?? SortOptions[0];

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LibrarySortOptionItem target = FindSortOption(settings.DefaultSort);
            if (!Equals(SelectedSortOption, target))
            {
                SelectedSortOption = target;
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
