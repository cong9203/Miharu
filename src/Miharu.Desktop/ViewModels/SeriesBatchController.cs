using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Shared multi-select and batch-action controller reused by <see cref="LibraryViewModel"/>
/// and <see cref="FavoritesViewModel"/> to avoid duplicating Ctrl/Shift range selection,
/// snapshot pruning, and batched SQLite operations.
/// </summary>
public sealed partial class SeriesBatchController : ObservableObject
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly IReadOnlyList<SeriesCardViewModel> _displayedCards;
    private readonly Func<IReadOnlyList<Shelf>> _getAvailableShelves;
    private readonly Func<IReadOnlyDictionary<Guid, HashSet<Guid>>> _getShelfMap;
    private readonly Action<IReadOnlyList<Guid>> _openBatchEditMetadata;
    private readonly HashSet<Guid> _selectedIds = [];
    private Guid? _anchorSeriesId;

    [ObservableProperty]
    private bool _isSelectionMode;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private bool _allSelectedFavorited;

    [ObservableProperty]
    private bool _isBatchShelfPopupOpen;

    [ObservableProperty]
    private bool _isBatchBusy;

    [ObservableProperty]
    private string? _batchStatusMessage;

    public SeriesBatchController(
        LibraryOrchestrator orchestrator,
        IReadOnlyList<SeriesCardViewModel> displayedCards,
        Func<IReadOnlyList<Shelf>> getAvailableShelves,
        Func<IReadOnlyDictionary<Guid, HashSet<Guid>>> getShelfMap,
        Action<IReadOnlyList<Guid>> openBatchEditMetadata)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(displayedCards);
        ArgumentNullException.ThrowIfNull(getAvailableShelves);
        ArgumentNullException.ThrowIfNull(getShelfMap);
        ArgumentNullException.ThrowIfNull(openBatchEditMetadata);

        _orchestrator = orchestrator;
        _displayedCards = displayedCards;
        _getAvailableShelves = getAvailableShelves;
        _getShelfMap = getShelfMap;
        _openBatchEditMetadata = openBatchEditMetadata;
    }

    public ObservableCollection<BatchShelfOptionViewModel> ShelfOptions { get; } = [];

    public bool HasAvailableShelves => ShelfOptions.Count > 0;

    public bool HasSelection => SelectedCount > 0;

    public bool ShowBatchActionBar => IsSelectionMode && SelectedCount > 0;

    public string SelectionCountLabel => SelectedCount == 1
        ? "1 selected"
        : $"{SelectedCount} selected";

    public string FavoriteBatchLabel => AllSelectedFavorited ? "Unfavorite" : "Favorite";

    public string SelectToggleLabel => IsSelectionMode ? "Done" : "Select";

    public bool HasBatchStatusMessage => !string.IsNullOrWhiteSpace(BatchStatusMessage);

    public IReadOnlyList<Guid> GetSelectedIds() => _selectedIds.ToArray();

    partial void OnIsSelectionModeChanged(bool value)
    {
        SyncCardStates();
        OnPropertyChanged(nameof(SelectToggleLabel));
        OnPropertyChanged(nameof(ShowBatchActionBar));
    }

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowBatchActionBar));
        OnPropertyChanged(nameof(SelectionCountLabel));
    }

    partial void OnAllSelectedFavoritedChanged(bool value) =>
        OnPropertyChanged(nameof(FavoriteBatchLabel));

    partial void OnBatchStatusMessageChanged(string? value) =>
        OnPropertyChanged(nameof(HasBatchStatusMessage));

    public void HandleSelectionClick(SeriesCardViewModel card, bool isCtrl, bool isShift)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (!IsSelectionMode)
        {
            IsSelectionMode = true;
        }

        if (isShift && _anchorSeriesId is { } anchorId)
        {
            int anchorIdx = IndexOfDisplayed(anchorId);
            int targetIdx = IndexOfDisplayed(card.SeriesId);
            if (anchorIdx >= 0 && targetIdx >= 0)
            {
                if (!isCtrl)
                {
                    _selectedIds.Clear();
                }

                int start = Math.Min(anchorIdx, targetIdx);
                int end = Math.Max(anchorIdx, targetIdx);
                for (int i = start; i <= end; i++)
                {
                    _selectedIds.Add(_displayedCards[i].SeriesId);
                }

                SyncCardStates();
                return;
            }
        }

        // Toggle individual item (both Ctrl+Click and plain click inside Selection Mode).
        if (!_selectedIds.Add(card.SeriesId))
        {
            _selectedIds.Remove(card.SeriesId);
        }

        _anchorSeriesId = card.SeriesId;
        SyncCardStates();
    }

    /// <summary>
    /// Prunes deleted or filtered-out series IDs cleanly after rescans or filter changes.
    /// </summary>
    public void SyncAfterListChange()
    {
        if (_selectedIds.Count > 0)
        {
            var visibleIds = new HashSet<Guid>(_displayedCards.Count);
            foreach (SeriesCardViewModel card in _displayedCards)
            {
                visibleIds.Add(card.SeriesId);
            }

            _selectedIds.RemoveWhere(id => !visibleIds.Contains(id));
            if (_anchorSeriesId is { } anchor && !visibleIds.Contains(anchor))
            {
                _anchorSeriesId = null;
            }
        }

        SyncCardStates();
    }

    public void ShowTransientStatus(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            BatchStatusMessage = message;
        }
    }

    [RelayCommand]
    public void ToggleSelectionMode()
    {
        if (IsSelectionMode)
        {
            ExitSelectionMode();
        }
        else
        {
            BatchStatusMessage = null;
            IsSelectionMode = true;
        }
    }

    [RelayCommand]
    public void ExitSelectionMode()
    {
        IsBatchShelfPopupOpen = false;
        _selectedIds.Clear();
        _anchorSeriesId = null;
        BatchStatusMessage = null;
        IsSelectionMode = false;
        SyncCardStates();
    }

    [RelayCommand]
    private void SelectAll()
    {
        if (!IsSelectionMode)
        {
            IsSelectionMode = true;
        }

        _selectedIds.Clear();
        foreach (SeriesCardViewModel card in _displayedCards)
        {
            _selectedIds.Add(card.SeriesId);
        }

        if (_displayedCards.Count > 0)
        {
            _anchorSeriesId = _displayedCards[^1].SeriesId;
        }

        SyncCardStates();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        IsBatchShelfPopupOpen = false;
        _selectedIds.Clear();
        _anchorSeriesId = null;
        BatchStatusMessage = null;
        SyncCardStates();
    }

    [RelayCommand]
    private void ToggleBatchShelfPopup()
    {
        if (IsBatchShelfPopupOpen)
        {
            IsBatchShelfPopupOpen = false;
            return;
        }

        RefreshShelfOptions();
        IsBatchShelfPopupOpen = true;
    }

    [RelayCommand]
    private async Task MarkReadAsync()
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        IsBatchBusy = true;
        try
        {
            await _orchestrator.SetSeriesCompletedBatchAsync(ids, isCompleted: true).ConfigureAwait(true);
            BatchStatusMessage = ids.Length == 1 ? "Marked 1 series as read." : $"Marked {ids.Length} series as read.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesBatchController.MarkReadAsync", ex);
            BatchStatusMessage = "Could not mark selected series as read.";
        }
        finally
        {
            IsBatchBusy = false;
        }
    }

    [RelayCommand]
    private async Task MarkUnreadAsync()
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        IsBatchBusy = true;
        try
        {
            await _orchestrator.SetSeriesCompletedBatchAsync(ids, isCompleted: false).ConfigureAwait(true);
            BatchStatusMessage = ids.Length == 1 ? "Marked 1 series as unread." : $"Marked {ids.Length} series as unread.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesBatchController.MarkUnreadAsync", ex);
            BatchStatusMessage = "Could not mark selected series as unread.";
        }
        finally
        {
            IsBatchBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        bool targetFavorite = !AllSelectedFavorited;
        IsBatchBusy = true;
        try
        {
            await _orchestrator.SetSeriesFavoriteBatchAsync(ids, targetFavorite).ConfigureAwait(true);
            BatchStatusMessage = targetFavorite
                ? $"Added {ids.Length} to Favorites."
                : $"Removed {ids.Length} from Favorites.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesBatchController.ToggleFavoriteAsync", ex);
            BatchStatusMessage = "Could not update favorite status.";
        }
        finally
        {
            IsBatchBusy = false;
        }
    }

    [RelayCommand]
    private void OpenEditMetadata()
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        IsBatchShelfPopupOpen = false;
        _openBatchEditMetadata(ids);
    }

    [RelayCommand]
    private async Task WriteComicInfoAsync()
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        IsBatchBusy = true;
        try
        {
            ComicInfoBatchWriteResult result = await _orchestrator.WriteSeriesComicInfoAsync(ids).ConfigureAwait(true);
            BatchStatusMessage = result.FormatSummary();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesBatchController.WriteComicInfoAsync", ex);
            BatchStatusMessage = "Failed to write ComicInfo.xml.";
        }
        finally
        {
            IsBatchBusy = false;
        }
    }

    private void RefreshShelfOptions()
    {
        IReadOnlyList<Shelf> shelves = _getAvailableShelves();
        IReadOnlyDictionary<Guid, HashSet<Guid>> shelfMap = _getShelfMap();
        Guid[] selected = _selectedIds.ToArray();

        ShelfOptions.Clear();
        foreach (Shelf shelf in shelves)
        {
            shelfMap.TryGetValue(shelf.Id, out HashSet<Guid>? members);
            int assignedCount = members is null ? 0 : selected.Count(id => members.Contains(id));
            bool allAssigned = selected.Length > 0 && assignedCount == selected.Length;
            bool partiallyAssigned = assignedCount > 0 && assignedCount < selected.Length;

            BatchShelfOptionViewModel? option = null;
            option = new BatchShelfOptionViewModel(
                shelf.Id,
                shelf.Name,
                shelf.IconKey,
                allAssigned,
                partiallyAssigned,
                new AsyncRelayCommand(() => ToggleBatchShelfOptionAsync(option!)));
            ShelfOptions.Add(option);
        }

        OnPropertyChanged(nameof(HasAvailableShelves));
    }

    private async Task ToggleBatchShelfOptionAsync(BatchShelfOptionViewModel option)
    {
        Guid[] ids = _selectedIds.ToArray();
        if (ids.Length == 0 || IsBatchBusy)
        {
            return;
        }

        bool addToShelf = !option.IsAllAssigned;
        IsBatchBusy = true;
        try
        {
            await _orchestrator.SetSeriesShelfMembershipBatchAsync(option.ShelfId, ids, addToShelf).ConfigureAwait(true);
            option.IsAllAssigned = addToShelf;
            option.IsPartiallyAssigned = false;
            BatchStatusMessage = addToShelf
                ? $"Added {ids.Length} to {option.Name}."
                : $"Removed {ids.Length} from {option.Name}.";
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SeriesBatchController.ToggleBatchShelfOptionAsync", ex);
            BatchStatusMessage = $"Could not update shelf '{option.Name}'.";
        }
        finally
        {
            IsBatchBusy = false;
        }
    }

    private int IndexOfDisplayed(Guid seriesId)
    {
        for (int i = 0; i < _displayedCards.Count; i++)
        {
            if (_displayedCards[i].SeriesId == seriesId)
            {
                return i;
            }
        }

        return -1;
    }

    private void SyncCardStates()
    {
        bool mode = IsSelectionMode;
        int selectedCount = 0;
        int favoritedCount = 0;

        foreach (SeriesCardViewModel card in _displayedCards)
        {
            card.IsSelectionMode = mode;
            bool isSelected = mode && _selectedIds.Contains(card.SeriesId);
            card.IsSelected = isSelected;
            if (isSelected)
            {
                selectedCount++;
                if (card.IsFavorite)
                {
                    favoritedCount++;
                }
            }
        }

        SelectedCount = selectedCount;
        AllSelectedFavorited = selectedCount > 0 && favoritedCount == selectedCount;

        if (selectedCount == 0 && IsBatchShelfPopupOpen)
        {
            IsBatchShelfPopupOpen = false;
        }
    }
}
