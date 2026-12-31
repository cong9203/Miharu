using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Redesigned Manga Card &amp; List Row ViewModel wrapping a <see cref="Series"/>, aggregate chapter/page
/// reading progress, asynchronous WebP cover loading, quick-read launch, favorite toggle, and
/// inline custom shelf assignment.
/// </summary>
public sealed partial class SeriesCardViewModel : ObservableObject
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly Action<SeriesCardViewModel> _openSeries;
    private readonly Action<SeriesCardViewModel>? _quickReadSeries;
    private readonly Func<IReadOnlyList<Shelf>>? _getAvailableShelves;
    private readonly Action<SeriesCardViewModel, bool, bool>? _selectionClicked;
    private readonly HashSet<Guid> _assignedShelfIds = [];

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isSmallView;

    [ObservableProperty]
    private bool _isInAnyShelf;

    [ObservableProperty]
    private bool _isShelfPickerOpen;

    [ObservableProperty]
    private bool _isSelectionMode;

    [ObservableProperty]
    private bool _isSelected;

    public SeriesCardViewModel(
        Series series,
        SeriesProgressSummary? progress,
        LibraryOrchestrator orchestrator,
        Action<SeriesCardViewModel> openSeries,
        string? categoryFolder = null,
        bool isGlassTransparencyEnabled = true,
        Action<SeriesCardViewModel>? quickReadSeries = null,
        Func<IReadOnlyList<Shelf>>? getAvailableShelves = null,
        IEnumerable<Guid>? initialShelfIds = null,
        bool isSmallView = false,
        Action<SeriesCardViewModel, bool, bool>? selectionClicked = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(openSeries);

        _orchestrator = orchestrator;
        _openSeries = openSeries;
        _quickReadSeries = quickReadSeries;
        _getAvailableShelves = getAvailableShelves;
        _selectionClicked = selectionClicked;

        Series = series;
        SeriesId = series.Id;
        CategoryFolder = categoryFolder;
        _isGlassTransparencyEnabled = isGlassTransparencyEnabled;
        _isSmallView = isSmallView;
        Title = series.Title;
        SortTitle = series.SortTitle;
        Author = series.Author;
        SeriesName = series.SeriesName;
        Tags = series.Tags;
        Year = series.Year;
        Characters = series.Characters;
        CoverPath = series.CoverPath;
        DominantColorHex = series.DominantColorHex;
        CreatedAtUtc = series.CreatedAtUtc;

        TotalChapters = progress?.TotalChapters ?? 0;
        CompletedChapters = progress?.CompletedChapters ?? 0;
        TotalPages = progress?.TotalPages ?? 0;
        ReadPages = progress?.ReadPages ?? 0;
        LastReadAtUtc = progress?.LastReadAtUtc;

        ReadingStatus = LibraryFilterCriteria.ComputeReadingStatus(progress);
        ReadingStatusText = ReadingStatus switch
        {
            ReadingStatus.Completed => "Completed",
            ReadingStatus.Reading => "Reading",
            _ => "Unread"
        };

        if (TotalPages > 0 && ReadPages > 0)
        {
            ProgressRatio = Math.Clamp((double)ReadPages / TotalPages, 0.0, 1.0);
        }
        else if (TotalChapters > 0 && CompletedChapters > 0)
        {
            ProgressRatio = Math.Clamp((double)CompletedChapters / TotalChapters, 0.0, 1.0);
        }
        else
        {
            ProgressRatio = 0.0;
        }

        ProgressPercent = ProgressRatio * 100.0;
        HasProgress = ProgressRatio > 0.0001;

        ChapterCountText = TotalChapters == 1
            ? "1 chapter"
            : $"{TotalChapters.ToString(CultureInfo.InvariantCulture)} chapters";
        TotalPagesText = TotalPages > 0
            ? $"{TotalPages.ToString(CultureInfo.InvariantCulture)}p"
            : string.Empty;
        MetadataSubtitle = !string.IsNullOrWhiteSpace(Author)
            ? $"{Author} · {ChapterCountText}"
            : ChapterCountText;

        _isFavorite = series.IsFavorite;

        if (initialShelfIds is not null)
        {
            foreach (Guid shelfId in initialShelfIds)
            {
                _assignedShelfIds.Add(shelfId);
            }

            _isInAnyShelf = _assignedShelfIds.Count > 0;
        }
    }

    public Series Series { get; }

    public Guid SeriesId { get; }

    public string? CategoryFolder { get; }

    public string Title { get; }

    public string SortTitle { get; }

    public string? Author { get; }

    public string? SeriesName { get; }

    public string? Tags { get; }

    public int? Year { get; }

    public string? Characters { get; }

    public string? CoverPath { get; }

    public string? DominantColorHex { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset? LastReadAtUtc { get; }

    public int TotalChapters { get; }

    public int CompletedChapters { get; }

    public int TotalPages { get; }

    public int ReadPages { get; }

    public ReadingStatus ReadingStatus { get; }

    public string ReadingStatusText { get; }

    public bool IsStatusUnread => ReadingStatus == ReadingStatus.Unread;

    public bool IsStatusReading => ReadingStatus == ReadingStatus.Reading;

    public bool IsStatusCompleted => ReadingStatus == ReadingStatus.Completed;

    public bool HasTotalPages => TotalPages > 0;

    public string TotalPagesText { get; }

    public string ChapterCountText { get; }

    public string MetadataSubtitle { get; }

    public double ProgressRatio { get; }

    public double ProgressPercent { get; }

    public bool HasProgress { get; }

    public bool HasCover => CoverBitmap is not null;

    public bool CanQuickRead => TotalChapters > 0;

    public bool SupportsSelection => _selectionClicked is not null;

    public void HandleSelectionClick(bool isCtrl, bool isShift) =>
        _selectionClicked?.Invoke(this, isCtrl, isShift);

    public ObservableCollection<SeriesShelfOptionViewModel> AvailableShelves { get; } = [];

    public bool HasAvailableShelves => AvailableShelves.Count > 0;

    public string FavoriteTooltip => IsFavorite ? "Remove from Favorites" : "Add to Favorites";

    public string AddToShelfTooltip => IsInAnyShelf ? "Manage custom shelves" : "Add to custom shelf";

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteTooltip));

    partial void OnIsInAnyShelfChanged(bool value) => OnPropertyChanged(nameof(AddToShelfTooltip));

    /// <summary>
    /// Synchronizes favorite state when toggled from another view (e.g. Library vs. Favorites).
    /// </summary>
    public void SyncFavoriteState(bool isFavorite) => IsFavorite = isFavorite;

    /// <summary>
    /// Synchronizes a single shelf membership toggle without rebuilding cards or closing open popups.
    /// </summary>
    public void SyncShelfMembership(Guid shelfId, bool isMember)
    {
        if (isMember)
        {
            _assignedShelfIds.Add(shelfId);
        }
        else
        {
            _assignedShelfIds.Remove(shelfId);
        }

        IsInAnyShelf = _assignedShelfIds.Count > 0;

        foreach (SeriesShelfOptionViewModel option in AvailableShelves)
        {
            if (option.ShelfId == shelfId)
            {
                option.IsAssigned = isMember;
                break;
            }
        }
    }

    /// <summary>
    /// Synchronizes the full set of assigned custom shelves for this series (e.g. after shelf deletion).
    /// </summary>
    public void SyncAllShelfMemberships(IEnumerable<Guid> shelfIds)
    {
        _assignedShelfIds.Clear();
        foreach (Guid shelfId in shelfIds)
        {
            _assignedShelfIds.Add(shelfId);
        }

        IsInAnyShelf = _assignedShelfIds.Count > 0;
        if (IsShelfPickerOpen)
        {
            RefreshShelfPickerOptions();
        }
    }

    /// <summary>
    /// Asynchronously loads the cached WebP cover thumbnail off the UI thread.
    /// </summary>
    public async Task LoadCoverAsync(AsyncCoverImageLoader coverLoader, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(CoverPath))
        {
            return;
        }

        Bitmap? bitmap = await coverLoader.LoadAsync(CoverPath, cancellationToken).ConfigureAwait(false);
        if (bitmap is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                CoverBitmap = bitmap;
            }
        });
    }

    [RelayCommand]
    private void Open() => _openSeries(this);

    [RelayCommand]
    private void QuickRead()
    {
        if (_quickReadSeries is not null && CanQuickRead)
        {
            _quickReadSeries(this);
            return;
        }

        _openSeries(this);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        bool previous = IsFavorite;
        bool target = !previous;
        IsFavorite = target;

        try
        {
            await _orchestrator.SetFavoriteAsync(SeriesId, target).ConfigureAwait(true);
        }
        catch (Exception)
        {
            IsFavorite = previous;
        }
    }

    [RelayCommand]
    private void ToggleShelfPicker()
    {
        if (IsShelfPickerOpen)
        {
            IsShelfPickerOpen = false;
            return;
        }

        RefreshShelfPickerOptions();
        IsShelfPickerOpen = true;
    }

    private void RefreshShelfPickerOptions()
    {
        IReadOnlyList<Shelf> shelves = _getAvailableShelves?.Invoke() ?? [];
        AvailableShelves.Clear();
        foreach (Shelf shelf in shelves)
        {
            Guid shelfId = shelf.Id;
            bool assigned = _assignedShelfIds.Contains(shelfId);
            SeriesShelfOptionViewModel? option = null;
            option = new SeriesShelfOptionViewModel(
                shelfId,
                shelf.Name,
                assigned,
                new AsyncRelayCommand(() => ToggleShelfOptionAsync(option!)),
                shelf.IconKey);
            AvailableShelves.Add(option);
        }

        OnPropertyChanged(nameof(HasAvailableShelves));
    }

    private async Task ToggleShelfOptionAsync(SeriesShelfOptionViewModel option)
    {
        bool previous = option.IsAssigned;
        bool target = !previous;
        option.IsAssigned = target;
        if (target)
        {
            _assignedShelfIds.Add(option.ShelfId);
        }
        else
        {
            _assignedShelfIds.Remove(option.ShelfId);
        }

        IsInAnyShelf = _assignedShelfIds.Count > 0;

        try
        {
            bool resulting = await _orchestrator.ToggleSeriesInShelfAsync(option.ShelfId, SeriesId).ConfigureAwait(true);
            SyncShelfMembership(option.ShelfId, resulting);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesCardViewModel.ToggleShelfOptionAsync", ex, $"SeriesId={SeriesId}; ShelfId={option.ShelfId}");
            SyncShelfMembership(option.ShelfId, previous);
        }
    }
}
