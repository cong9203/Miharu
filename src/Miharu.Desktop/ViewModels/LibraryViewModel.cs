using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    private readonly LibraryOrchestrator _orchestrator;
    private readonly IFolderPickerService _folderPicker;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly List<SeriesCardViewModel> _allCards = [];
    private CancellationTokenSource? _coverLoadCts;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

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
        ThemeService themeService)
        : base(
            NavSection.Library,
            "Library",
            "Your local manga shelves, cleanly organized.")
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(folderPicker);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);

        _orchestrator = orchestrator;
        _folderPicker = folderPicker;
        _coverLoader = coverLoader;
        _themeService = themeService;

        SortOptions =
        [
            new LibrarySortOptionItem(LibrarySortOption.TitleAscending, "Title (A–Z)"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyAdded, "Recently Added"),
            new LibrarySortOptionItem(LibrarySortOption.RecentlyRead, "Recently Read")
        ];
        _selectedSortOption = SortOptions[0];

        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
        _orchestrator.ScanStateChanged += OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
    }

    /// <summary>
    /// Raised when the user opens a series card (hook ready for Brief #7 Series Details).
    /// </summary>
    public event EventHandler<Series>? SeriesOpenRequested;

    public IReadOnlyList<LibrarySortOptionItem> SortOptions { get; }

    public ObservableCollection<LibraryRootItemViewModel> LibraryRoots { get; } = [];

    public ObservableCollection<SeriesCardViewModel> SeriesCards { get; } = [];

    public bool HasScanStatus => IsScanning || !string.IsNullOrWhiteSpace(ScanStatusText);

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool ShowEmptyLibraryState => !HasRoots && !IsScanning;

    public bool ShowEmptyRootsState => HasRoots && !HasAnySeries && !IsScanning;

    public bool ShowSeriesGrid => SeriesCards.Count > 0;

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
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
        RefreshLibraryCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasAnySeriesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyRootsState));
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
        foreach (LibraryRoot root in snapshot.Roots)
        {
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
            var card = new SeriesCardViewModel(series, progress, _orchestrator, OpenSeries);
            _allCards.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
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
        _orchestrator.ScanStateChanged -= OnScanStateChanged;
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        CancelCoverLoads();
    }

    private void ApplyFilterAndSort()
    {
        string query = SearchQuery.Trim();
        IEnumerable<SeriesCardViewModel> filtered = string.IsNullOrEmpty(query)
            ? _allCards
            : _allCards.Where(card => MatchesSearch(card, query));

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

        IsEmptySearch = HasAnySeries && SeriesCards.Count == 0;
        OnPropertyChanged(nameof(ShowSeriesGrid));
        UpdateSeriesCountLabel(query);
    }

    private void UpdateSeriesCountLabel(string query)
    {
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

        SeriesCountLabel = string.IsNullOrEmpty(query)
            ? $"{_allCards.Count} series"
            : $"{SeriesCards.Count} of {_allCards.Count} series";
    }

    private static bool MatchesSearch(SeriesCardViewModel card, string query) =>
        ContainsIgnoreCase(card.Title, query) ||
        ContainsIgnoreCase(card.Writer, query) ||
        ContainsIgnoreCase(card.Penciller, query) ||
        ContainsIgnoreCase(card.Tags, query);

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
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);
    }

    private void CancelCoverLoads()
    {
        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;
    }
}
