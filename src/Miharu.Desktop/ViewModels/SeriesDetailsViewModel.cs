using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Formatting;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Selectable custom shelf option shown inside the Series Details Shelves picker popup.
/// </summary>
public sealed partial class SeriesShelfOptionViewModel : ObservableObject, IShelfPickerOption
{
    [ObservableProperty]
    private bool _isAssigned;

    public SeriesShelfOptionViewModel(
        Guid shelfId,
        string name,
        bool isAssigned,
        IRelayCommand toggleCommand,
        string iconKey = Shelf.DefaultIconKey)
    {
        ShelfId = shelfId;
        Name = name;
        _isAssigned = isAssigned;
        ToggleCommand = toggleCommand;
        IconKind = ShelfIconHelper.ResolveIconKind(iconKey);
    }

    public Guid ShelfId { get; }

    public string Name { get; }

    public MiharuIconKind IconKind { get; }

    public bool IsHighlighted => IsAssigned;
    public bool IsIconFilled => IsAssigned;
    public bool ShowCheckMark => IsAssigned;
    public bool ShowPartialMark => false;

    public IRelayCommand ToggleCommand { get; }

    ICommand IShelfPickerOption.ToggleCommand => ToggleCommand;

    partial void OnIsAssignedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsHighlighted));
        OnPropertyChanged(nameof(IsIconFilled));
        OnPropertyChanged(nameof(ShowCheckMark));
    }
}

/// <summary>
/// ViewModel for the Series Details screen: displays metadata, 2:3 cover art, tag chips,
/// primary Continue / Start Reading CTA, Favorite sync, custom shelves assignment, and naturally sorted chapter list.
/// </summary>
public sealed partial class SeriesDetailsViewModel : ObservableObject, IDisposable
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly Action _navigateBack;
    private readonly Action<Series, IReadOnlyList<Chapter>, Chapter, int, ReadingProgress?> _openReader;
    private readonly Action<MetadataFilter> _openMetadataFilter;
    private readonly Func<bool>? _shouldAutoSyncComicInfo;
    private readonly List<Chapter> _orderedChapters = [];
    private readonly Dictionary<Guid, ReadingProgress> _progressByChapter = [];

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _coverCts;
    private Chapter? _primaryTargetChapter;
    private int _primaryTargetPageIndex;
    private ReadingProgress? _primaryTargetProgress;
    private bool _disposed;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isLoading = true;

    [ObservableProperty]
    private bool _isDescendingOrder;

    [ObservableProperty]
    private string _primaryActionText = "Start Reading";

    [ObservableProperty]
    private bool _canStartReading;

    [ObservableProperty]
    private string _chapterCountBadgeText = "0 chapters";

    [ObservableProperty]
    private string _readingStatusText = "Unread";

    [ObservableProperty]
    private bool _isStatusCompleted;

    [ObservableProperty]
    private bool _isStatusReading;

    [ObservableProperty]
    private string? _totalSizeBadgeText;

    [ObservableProperty]
    private bool _hasChapters;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _seriesName;

    [ObservableProperty]
    private string? _author;

    [ObservableProperty]
    private string? _yearText;

    [ObservableProperty]
    private IReadOnlyList<string> _tags = [];

    [ObservableProperty]
    private IReadOnlyList<string> _characters = [];

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isEditMetadataOpen;

    [ObservableProperty]
    private EditMetadataViewModel? _editMetadata;

    [ObservableProperty]
    private bool _isShelfPickerOpen;

    [ObservableProperty]
    private int _assignedShelfCount;

    public SeriesDetailsViewModel(
        Series series,
        NavSection returnSection,
        LibraryOrchestrator orchestrator,
        AsyncCoverImageLoader coverLoader,
        ThemeService themeService,
        Action navigateBack,
        Action<Series, IReadOnlyList<Chapter>, Chapter, int, ReadingProgress?> openReader,
        Action<MetadataFilter> openMetadataFilter,
        string? backLabelOverride = null,
        Func<bool>? shouldAutoSyncComicInfo = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(navigateBack);
        ArgumentNullException.ThrowIfNull(openReader);
        ArgumentNullException.ThrowIfNull(openMetadataFilter);

        Series = series;
        ReturnSection = returnSection;
        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _themeService = themeService;
        _navigateBack = navigateBack;
        _openReader = openReader;
        _openMetadataFilter = openMetadataFilter;
        _shouldAutoSyncComicInfo = shouldAutoSyncComicInfo;

        BackLabel = !string.IsNullOrWhiteSpace(backLabelOverride)
            ? backLabelOverride
            : returnSection == NavSection.Favorites ? "Back to Favorites" : "Back to Library";
        _isFavorite = series.IsFavorite;
        _isGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;

        ApplySeriesMetadata(series);

        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
        _orchestrator.LibraryDataChanged += OnLibraryDataChanged;
        _themeService.ThemeChanged += OnThemeChanged;

        _ = LoadCoverAsync(series.CoverPath);
        _ = RefreshAsync();
    }

    public Series Series { get; private set; }

    public NavSection ReturnSection { get; }

    public string BackLabel { get; }

    public bool HasSeriesName => !string.IsNullOrWhiteSpace(SeriesName);

    public bool HasAuthor => !string.IsNullOrWhiteSpace(Author);

    public bool HasYear => !string.IsNullOrWhiteSpace(YearText);

    public bool HasTags => Tags.Count > 0;

    public bool HasCharacters => Characters.Count > 0;

    public bool HasTotalSize => !string.IsNullOrWhiteSpace(TotalSizeBadgeText);

    public bool IsStatusUnread => !IsStatusCompleted && !IsStatusReading;

    public ObservableCollection<ChapterItemViewModel> Chapters { get; } = [];

    public ObservableCollection<SeriesShelfOptionViewModel> AvailableShelves { get; } = [];

    public bool HasAvailableShelves => AvailableShelves.Count > 0;

    public bool HasAssignedShelves => AssignedShelfCount > 0;

    public string ShelvesButtonText => AssignedShelfCount > 0 ? $"Shelves ({AssignedShelfCount})" : "Shelves";

    public bool HasCover => CoverBitmap is not null;

    public bool ShowEmptyChapters => !IsLoading && !HasChapters;

    public string FavoriteButtonText => IsFavorite ? "Favorited" : "Favorite";

    public string SortOrderTooltip => IsDescendingOrder
        ? "Showing newest chapters first (click for ascending)"
        : "Showing chapter 1 first (click for descending)";

    public string SortOrderLabel => IsDescendingOrder ? "Descending" : "Ascending";

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteButtonText));

    partial void OnAssignedShelfCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasAssignedShelves));
        OnPropertyChanged(nameof(ShelvesButtonText));
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyChapters));

    partial void OnHasChaptersChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyChapters));

    partial void OnCanStartReadingChanged(bool value) => PrimaryActionCommand.NotifyCanExecuteChanged();

    partial void OnSeriesNameChanged(string? value) => OnPropertyChanged(nameof(HasSeriesName));

    partial void OnAuthorChanged(string? value) => OnPropertyChanged(nameof(HasAuthor));

    partial void OnYearTextChanged(string? value) => OnPropertyChanged(nameof(HasYear));

    partial void OnTagsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasTags));

    partial void OnCharactersChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasCharacters));

    partial void OnTotalSizeBadgeTextChanged(string? value) => OnPropertyChanged(nameof(HasTotalSize));

    partial void OnIsStatusCompletedChanged(bool value) => OnPropertyChanged(nameof(IsStatusUnread));

    partial void OnIsStatusReadingChanged(bool value) => OnPropertyChanged(nameof(IsStatusUnread));

    partial void OnIsDescendingOrderChanged(bool value)
    {
        OnPropertyChanged(nameof(SortOrderTooltip));
        OnPropertyChanged(nameof(SortOrderLabel));
        RebuildChapterItems();
    }

    /// <summary>
    /// Reloads chapters and per-chapter reading progress off the UI thread.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        var nextCts = new CancellationTokenSource();
        CancellationToken ct = nextCts.Token;
        CancellationTokenSource? previous = Interlocked.Exchange(ref _loadCts, nextCts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            Task<SeriesDetailsSnapshot?> detailsTask = _orchestrator.LoadSeriesDetailsAsync(Series.Id, ct);
            Task<IReadOnlyList<Shelf>> shelvesTask = _orchestrator.GetShelvesAsync(ct);
            Task<IReadOnlyList<Guid>> assignedShelfIdsTask = _orchestrator.GetShelfIdsForSeriesAsync(Series.Id, ct);

            await Task.WhenAll(detailsTask, shelvesTask, assignedShelfIdsTask).ConfigureAwait(false);

            SeriesDetailsSnapshot? snapshot = detailsTask.Result;
            if (snapshot is null || ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            List<Chapter> sorted = SortChaptersNaturally(snapshot.Chapters);
            IReadOnlyList<Shelf> shelves = shelvesTask.Result;
            HashSet<Guid> assignedSet = [.. assignedShelfIdsTask.Result];

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                Series = snapshot.Series;
                IsFavorite = snapshot.Series.IsFavorite;
                ApplySeriesMetadata(snapshot.Series);
                SyncAvailableShelves(shelves, assignedSet);

                _orderedChapters.Clear();
                _orderedChapters.AddRange(sorted);

                _progressByChapter.Clear();
                foreach (KeyValuePair<Guid, ReadingProgress> kvp in snapshot.ProgressByChapter)
                {
                    _progressByChapter[kvp.Key] = kvp.Value;
                }

                IsLoading = false;
                HasChapters = _orderedChapters.Count > 0;
                RebuildChapterItems();
                UpdatePrimaryActionAndStats();
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh or disposal.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesDetailsViewModel.RefreshAsync", ex, $"SeriesId={Series.Id}");
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    IsLoading = false;
                }
            });
        }
    }

    [RelayCommand]
    private void GoBack() => _navigateBack();

    [RelayCommand(CanExecute = nameof(CanStartReading))]
    private void PrimaryAction()
    {
        if (_primaryTargetChapter is null || _orderedChapters.Count == 0)
        {
            return;
        }

        _openReader(Series, _orderedChapters, _primaryTargetChapter, _primaryTargetPageIndex, _primaryTargetProgress);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        bool previous = IsFavorite;
        bool target = !previous;
        IsFavorite = target;

        try
        {
            await _orchestrator.SetFavoriteAsync(Series.Id, target).ConfigureAwait(true);
        }
        catch (Exception)
        {
            IsFavorite = previous;
        }
    }

    [RelayCommand]
    private void ToggleSortOrder() => IsDescendingOrder = !IsDescendingOrder;

    [RelayCommand]
    private void ToggleShelfPicker() => IsShelfPickerOpen = !IsShelfPickerOpen;

    private async Task ToggleSeriesInShelfAsync(SeriesShelfOptionViewModel option)
    {
        bool previous = option.IsAssigned;
        bool target = !previous;
        option.IsAssigned = target;
        AssignedShelfCount = AvailableShelves.Count(static s => s.IsAssigned);

        try
        {
            bool actual = await _orchestrator.ToggleSeriesInShelfAsync(option.ShelfId, Series.Id).ConfigureAwait(true);
            option.IsAssigned = actual;
            AssignedShelfCount = AvailableShelves.Count(static s => s.IsAssigned);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesDetailsViewModel.ToggleSeriesInShelfAsync", ex, $"SeriesId={Series.Id}, ShelfId={option.ShelfId}");
            option.IsAssigned = previous;
            AssignedShelfCount = AvailableShelves.Count(static s => s.IsAssigned);
        }
    }

    private void SyncAvailableShelves(IReadOnlyList<Shelf> shelves, IReadOnlySet<Guid> assignedShelfIds)
    {
        AvailableShelves.Clear();
        int count = 0;
        foreach (Shelf shelf in shelves)
        {
            bool isAssigned = assignedShelfIds.Contains(shelf.Id);
            if (isAssigned)
            {
                count++;
            }

            SeriesShelfOptionViewModel? option = null;
            option = new SeriesShelfOptionViewModel(
                shelf.Id,
                shelf.Name,
                isAssigned,
                new AsyncRelayCommand(() => ToggleSeriesInShelfAsync(option!)),
                shelf.IconKey);
            AvailableShelves.Add(option);
        }

        AssignedShelfCount = count;
        OnPropertyChanged(nameof(HasAvailableShelves));
    }

    [RelayCommand]
    private void OpenEditMetadata()
    {
        EditMetadata = new EditMetadataViewModel(
            Series,
            _orchestrator,
            OnMetadataSaved,
            CloseEditMetadata,
            _shouldAutoSyncComicInfo);
        IsEditMetadataOpen = true;
    }

    [RelayCommand]
    private void CloseEditMetadata()
    {
        IsEditMetadataOpen = false;
        EditMetadata = null;
    }

    [RelayCommand]
    private void FilterBySeries()
    {
        if (!string.IsNullOrWhiteSpace(SeriesName))
        {
            _openMetadataFilter(new MetadataFilter(MetadataFilterKind.Series, SeriesName.Trim()));
        }
    }

    [RelayCommand]
    private void FilterByAuthor()
    {
        if (!string.IsNullOrWhiteSpace(Author))
        {
            _openMetadataFilter(new MetadataFilter(MetadataFilterKind.Author, Author.Trim()));
        }
    }

    [RelayCommand]
    private void FilterByTag(string? tag)
    {
        if (!string.IsNullOrWhiteSpace(tag))
        {
            _openMetadataFilter(new MetadataFilter(MetadataFilterKind.Tag, tag.Trim()));
        }
    }

    [RelayCommand]
    private void FilterByCharacter(string? character)
    {
        if (!string.IsNullOrWhiteSpace(character))
        {
            _openMetadataFilter(new MetadataFilter(MetadataFilterKind.Character, character.Trim()));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        _orchestrator.LibraryDataChanged -= OnLibraryDataChanged;
        _themeService.ThemeChanged -= OnThemeChanged;

        CancellationTokenSource? loadCts = Interlocked.Exchange(ref _loadCts, null);
        loadCts?.Cancel();
        loadCts?.Dispose();

        CancellationTokenSource? coverCts = Interlocked.Exchange(ref _coverCts, null);
        coverCts?.Cancel();
        coverCts?.Dispose();
    }

    private void RebuildChapterItems()
    {
        Chapters.Clear();
        IEnumerable<Chapter> sequence = IsDescendingOrder
            ? _orderedChapters.AsEnumerable().Reverse()
            : _orderedChapters;

        foreach (Chapter chapter in sequence)
        {
            _progressByChapter.TryGetValue(chapter.Id, out ReadingProgress? progress);
            Chapters.Add(new ChapterItemViewModel(chapter, progress, OpenChapter, ToggleChapterCompletedAsync));
        }
    }

    private void UpdatePrimaryActionAndStats()
    {
        int total = _orderedChapters.Count;
        long totalBytes = 0;
        for (int i = 0; i < _orderedChapters.Count; i++)
        {
            if (_orderedChapters[i].FileSizeBytes > 0)
            {
                totalBytes += _orderedChapters[i].FileSizeBytes;
            }
        }

        ChapterCountBadgeText = $"{total} {(total == 1 ? "chapter" : "chapters")}";
        TotalSizeBadgeText = totalBytes > 0 ? ByteSizeFormatter.Format(totalBytes) : null;

        if (total == 0)
        {
            CanStartReading = false;
            _primaryTargetChapter = null;
            _primaryTargetPageIndex = 0;
            _primaryTargetProgress = null;
            PrimaryActionText = "No Chapters";
            ReadingStatusText = "Unread";
            IsStatusCompleted = false;
            IsStatusReading = false;
            return;
        }

        int completedCount = 0;
        bool hasAnyProgress = false;
        Chapter? mostRecentInProgress = null;
        ReadingProgress? mostRecentInProgressData = null;
        Chapter? firstUnreadAfterCompleted = null;
        int highestCompletedIndex = -1;

        for (int i = 0; i < _orderedChapters.Count; i++)
        {
            Chapter chapter = _orderedChapters[i];
            if (_progressByChapter.TryGetValue(chapter.Id, out ReadingProgress? progress))
            {
                hasAnyProgress = true;
                if (progress.IsCompleted)
                {
                    completedCount++;
                    highestCompletedIndex = i;
                }
                else if (mostRecentInProgressData is null || progress.LastReadAtUtc > mostRecentInProgressData.LastReadAtUtc)
                {
                    mostRecentInProgress = chapter;
                    mostRecentInProgressData = progress;
                }
            }
        }

        if (highestCompletedIndex >= 0 && highestCompletedIndex + 1 < _orderedChapters.Count)
        {
            firstUnreadAfterCompleted = _orderedChapters[highestCompletedIndex + 1];
        }

        if (completedCount == total)
        {
            ReadingStatusText = "Completed";
            IsStatusCompleted = true;
            IsStatusReading = false;
        }
        else if (completedCount > 0 || hasAnyProgress)
        {
            ReadingStatusText = "Reading";
            IsStatusCompleted = false;
            IsStatusReading = true;
        }
        else
        {
            ReadingStatusText = "Unread";
            IsStatusCompleted = false;
            IsStatusReading = false;
        }

        CanStartReading = true;

        if (mostRecentInProgress is not null && mostRecentInProgressData is not null)
        {
            _primaryTargetChapter = mostRecentInProgress;
            int totalPages = Math.Max(mostRecentInProgress.PageCount, mostRecentInProgressData.TotalPages);
            _primaryTargetPageIndex = totalPages > 0
                ? Math.Clamp(mostRecentInProgressData.CurrentPageIndex, 0, totalPages - 1)
                : Math.Max(0, mostRecentInProgressData.CurrentPageIndex);
            _primaryTargetProgress = mostRecentInProgressData;
            PrimaryActionText = $"Continue {FormatShortChapterLabel(mostRecentInProgress)}";
            return;
        }

        if (firstUnreadAfterCompleted is not null)
        {
            _primaryTargetChapter = firstUnreadAfterCompleted;
            _primaryTargetPageIndex = 0;
            _progressByChapter.TryGetValue(firstUnreadAfterCompleted.Id, out _primaryTargetProgress);
            PrimaryActionText = $"Continue {FormatShortChapterLabel(firstUnreadAfterCompleted)}";
            return;
        }

        if (completedCount == total)
        {
            _primaryTargetChapter = _orderedChapters[0];
            _primaryTargetPageIndex = 0;
            _progressByChapter.TryGetValue(_orderedChapters[0].Id, out _primaryTargetProgress);
            PrimaryActionText = "Read Again";
            return;
        }

        _primaryTargetChapter = _orderedChapters[0];
        _primaryTargetPageIndex = 0;
        _primaryTargetProgress = null;
        PrimaryActionText = "Start Reading";
    }

    private void OpenChapter(ChapterItemViewModel item)
    {
        if (_orderedChapters.Count == 0)
        {
            return;
        }

        _openReader(Series, _orderedChapters, item.Chapter, item.ResumePageIndex, item.Progress);
    }

    private async Task ToggleChapterCompletedAsync(ChapterItemViewModel item)
    {
        bool targetCompleted = !item.IsCompleted;
        try
        {
            await _orchestrator.SetChapterCompletedAsync(Series, item.Chapter, targetCompleted).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Refresh will reconcile state if persistence fails.
        }
    }

    private async Task LoadCoverAsync(string? coverPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath))
        {
            return;
        }

        var nextCts = new CancellationTokenSource();
        CancellationToken ct = nextCts.Token;
        CancellationTokenSource? previous = Interlocked.Exchange(ref _coverCts, nextCts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            Bitmap? bitmap = await _coverLoader.LoadAsync(coverPath, ct).ConfigureAwait(false);
            if (bitmap is null || ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (!ct.IsCancellationRequested && !_disposed)
                {
                    CoverBitmap = bitmap;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer load or disposal.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesDetailsViewModel.LoadCoverAsync", ex, $"CoverPath={coverPath}");
        }
    }

    private void OnSeriesFavoriteChanged(object? sender, SeriesFavoriteChangedEventArgs e)
    {
        if (e.SeriesId != Series.Id || _disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                IsFavorite = e.IsFavorite;
            }
        });
    }

    private void OnLibraryDataChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            _ = RefreshAsync();
        }
    }

    internal static List<Chapter> SortChaptersNaturally(IReadOnlyList<Chapter> chapters) =>
        chapters
            .OrderBy(static c => c.VolumeNumber.HasValue ? 0 : 1)
            .ThenBy(static c => c.VolumeNumber ?? double.MaxValue)
            .ThenBy(static c => c.ChapterNumber.HasValue ? 0 : 1)
            .ThenBy(static c => c.ChapterNumber ?? double.MaxValue)
            .ThenBy(static c => c.SortKey, NaturalStringComparer.OrdinalIgnoreCase)
            .ThenBy(static c => c.Title, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string FormatShortChapterLabel(Chapter chapter)
    {
        if (chapter.ChapterNumber.HasValue)
        {
            return $"Ch. {chapter.ChapterNumber.Value.ToString("0.##", CultureInfo.InvariantCulture)}";
        }

        return chapter.Title.Length > 24
            ? string.Concat(chapter.Title.AsSpan(0, 21), "...")
            : chapter.Title;
    }

    private void OnMetadataSaved(Series updatedSeries)
    {
        Series = updatedSeries;
        ApplySeriesMetadata(updatedSeries);
        CloseEditMetadata();
    }

    private void ApplySeriesMetadata(Series series)
    {
        Title = series.Title;
        SeriesName = string.IsNullOrWhiteSpace(series.SeriesName) ? null : series.SeriesName.Trim();
        Author = string.IsNullOrWhiteSpace(series.Author) ? null : series.Author.Trim();
        YearText = series.Year.HasValue ? series.Year.Value.ToString(CultureInfo.InvariantCulture) : null;
        Tags = ParseDelimitedList(series.Tags, maxItems: 12);
        Characters = ParseDelimitedList(series.Characters, maxItems: 16);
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

    private static IReadOnlyList<string> ParseDelimitedList(string? raw, int maxItems)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxItems)
            .ToArray();
    }
}
