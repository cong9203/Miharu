using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    partial void OnShelfDialogErrorChanged(string? value) => OnPropertyChanged(nameof(HasShelfDialogError));

    partial void OnShelfNameInputChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(ShelfDialogError) && !string.IsNullOrWhiteSpace(value))
        {
            ShelfDialogError = null;
        }
    }

    [RelayCommand]
    private void OpenCreateShelfDialog()
    {
        if (!CanAddShelf || IsInReaderMode)
        {
            return;
        }

        _editingShelfId = null;
        ShelfDialogTitle = "Add Shelf";
        ShelfDialogConfirmLabel = "Create";
        ShelfNameInput = string.Empty;
        SelectedShelfIconKey = Shelf.DefaultIconKey;
        RebuildShelfIconOptions(SelectedShelfIconKey);
        ShelfDialogError = null;
        IsShelfDialogOpen = true;
    }

    [RelayCommand]
    private void CancelShelfDialog()
    {
        IsShelfDialogOpen = false;
        ShelfDialogError = null;
        _editingShelfId = null;
    }

    [RelayCommand]
    private async Task SubmitShelfDialogAsync()
    {
        string trimmed = ShelfNameInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            ShelfDialogError = "Please enter a shelf name.";
            return;
        }

        try
        {
            if (_editingShelfId is { } renameId)
            {
                await _orchestrator.RenameShelfAsync(renameId, trimmed, SelectedShelfIconKey).ConfigureAwait(true);
            }
            else
            {
                if (!CanAddShelf)
                {
                    ShelfDialogError = $"You can create at most {Shelf.MaxCustomShelves} custom shelves.";
                    return;
                }

                await _orchestrator.CreateShelfAsync(trimmed, SelectedShelfIconKey).ConfigureAwait(true);
            }

            IsShelfDialogOpen = false;
            ShelfDialogError = null;
            _editingShelfId = null;
        }
        catch (Exception ex)
        {
            ShelfDialogError = ex.Message;
        }
    }

    private void RebuildShelfIconOptions(string selectedKey)
    {
        string normalized = Shelf.NormalizeIconKey(selectedKey);
        ShelfIconOptions.Clear();
        foreach (ShelfIconOption option in ShelfIconHelper.Options)
        {
            ShelfIconOptions.Add(new ShelfIconOptionViewModel(
                option.Key,
                option.IconKind,
                option.Label,
                string.Equals(option.Key, normalized, StringComparison.OrdinalIgnoreCase),
                SelectShelfIcon));
        }
    }

    private void SelectShelfIcon(string iconKey)
    {
        SelectedShelfIconKey = Shelf.NormalizeIconKey(iconKey);
        foreach (ShelfIconOptionViewModel opt in ShelfIconOptions)
        {
            opt.IsSelected = string.Equals(opt.Key, SelectedShelfIconKey, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void OpenRenameShelfDialog(Shelf shelf)
    {
        if (IsInReaderMode)
        {
            return;
        }

        _editingShelfId = shelf.Id;
        ShelfDialogTitle = "Edit Shelf";
        ShelfDialogConfirmLabel = "Save";
        ShelfNameInput = shelf.Name;
        SelectedShelfIconKey = Shelf.NormalizeIconKey(shelf.IconKey);
        RebuildShelfIconOptions(SelectedShelfIconKey);
        ShelfDialogError = null;
        IsShelfDialogOpen = true;
    }

    private void OnBatchEditMetadataRequested(object? sender, IReadOnlyList<Guid> seriesIds)
    {
        if (seriesIds.Count == 0 || IsInReaderMode)
        {
            return;
        }

        SeriesBatchController? sourceBatch = ReferenceEquals(sender, FavoritesSection)
            ? FavoritesSection.Batch
            : LibrarySection.Batch;

        BatchEditMetadata = new BatchEditMetadataViewModel(
            seriesIds,
            _orchestrator,
            _settingsService.Current.SyncMetadataToComicInfoXml,
            onApplied: summary =>
            {
                IsBatchEditMetadataOpen = false;
                BatchEditMetadata = null;
                sourceBatch.ShowTransientStatus(summary);
            },
            onCancelled: CloseBatchEditMetadata);
        IsBatchEditMetadataOpen = true;
    }

    [RelayCommand]
    public void CloseBatchEditMetadata()
    {
        IsBatchEditMetadataOpen = false;
        BatchEditMetadata = null;
    }

    private async Task MoveShelfAsync(Guid shelfId, int delta)
    {
        int currentIndex = -1;
        for (int i = 0; i < CustomShelves.Count; i++)
        {
            if (CustomShelves[i].ShelfId == shelfId)
            {
                currentIndex = i;
                break;
            }
        }

        int targetIndex = currentIndex + delta;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= CustomShelves.Count)
        {
            return;
        }

        List<Guid> orderedIds = CustomShelves.Select(static s => s.ShelfId).ToList();
        (orderedIds[currentIndex], orderedIds[targetIndex]) = (orderedIds[targetIndex], orderedIds[currentIndex]);

        try
        {
            await _orchestrator.ReorderShelvesAsync(orderedIds).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.MoveShelfAsync", ex, $"ShelfId={shelfId}, Delta={delta}");
        }
    }

    private async Task DeleteShelfAsync(Guid shelfId)
    {
        if (ActiveShelfId == shelfId)
        {
            ActiveShelfId = null;
            LibrarySection.ClearShelfSelection();
            if (!IsInReaderMode && !IsViewingSeriesDetails)
            {
                SelectedSection = NavSection.Library;
                CurrentContent = LibrarySection;
            }

            UpdateNavSelection(SelectedSection);
        }

        try
        {
            await _orchestrator.DeleteShelfAsync(shelfId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.DeleteShelfAsync", ex, $"ShelfId={shelfId}");
        }
    }

    private async Task ExitReaderToShelfAsync(Shelf shelf)
    {
        try
        {
            if (IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, false);
            }

            await CloseActiveReaderAsync().ConfigureAwait(true);
            IsInReaderMode = false;
            SelectCustomShelf(shelf);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.ExitReaderToShelfAsync", ex, $"ShelfId={shelf.Id}");
        }
    }

    private void SyncCustomShelves(IReadOnlyList<Shelf> shelves)
    {
        if (ActiveShelfId is { } activeId && !shelves.Any(s => s.Id == activeId))
        {
            ActiveShelfId = null;
            LibrarySection.ClearShelfSelection();
            if (!IsInReaderMode && !IsViewingSeriesDetails && SelectedSection == NavSection.Library)
            {
                CurrentContent = LibrarySection;
            }
        }

        bool expanded = !IsSidebarCollapsed;
        CustomShelves.Clear();
        for (int i = 0; i < shelves.Count; i++)
        {
            Shelf shelf = shelves[i];
            Guid capturedId = shelf.Id;
            bool isSelected = SelectedSection == NavSection.Library && ActiveShelfId == capturedId;
            bool canMoveUp = i > 0;
            bool canMoveDown = i < shelves.Count - 1;

            CustomShelves.Add(new ShelfNavItemViewModel(
                shelf: shelf,
                isSelected: isSelected,
                isExpanded: expanded,
                canMoveUp: canMoveUp,
                canMoveDown: canMoveDown,
                selectCommand: new RelayCommand(() => SelectCustomShelf(shelf)),
                renameCommand: new RelayCommand(() => OpenRenameShelfDialog(shelf)),
                moveUpCommand: new AsyncRelayCommand(() => MoveShelfAsync(capturedId, -1)),
                moveDownCommand: new AsyncRelayCommand(() => MoveShelfAsync(capturedId, +1)),
                deleteCommand: new AsyncRelayCommand(() => DeleteShelfAsync(capturedId))));
        }

        UpdateNavSelection(SelectedSection);
        OnPropertyChanged(nameof(HasCustomShelves));
        OnPropertyChanged(nameof(CanAddShelf));
    }

    /// <summary>
    /// Reloads a unified <see cref="LibrarySnapshot"/> off the UI thread and pushes it to all sections.
    /// </summary>
    public async Task RefreshLibrarySnapshotAsync()
    {
        if (_disposed)
        {
            return;
        }

        var nextCts = new CancellationTokenSource();
        CancellationToken ct = nextCts.Token;
        CancellationTokenSource? previous = Interlocked.Exchange(ref _refreshCts, nextCts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            LibrarySnapshot snapshot = await _orchestrator.LoadSnapshotAsync(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }

                LibrarySection.ApplySnapshot(snapshot);
                ContinueReadingSection.ApplySnapshot(snapshot);
                FavoritesSection.ApplySnapshot(snapshot);
                _settingsViewModel.ApplySnapshot(snapshot);
                SyncCustomShelves(snapshot.Shelves);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh or shutdown.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.RefreshLibrarySnapshotAsync", ex);
            Dispatcher.UIThread.Post(() =>
                _settingsViewModel.UpdateDatabaseStatus($"Library load error: {ex.Message}"));
        }
    }

    private void OnLibrarySeriesOpenRequested(object? sender, Series series)
    {
        string? backOverride = LibrarySection.ActiveShelf is { } activeShelf
            ? $"Back to {activeShelf.Name}"
            : null;
        OpenSeriesDetails(series, NavSection.Library, backOverride);
    }

    private void OnFavoritesSeriesOpenRequested(object? sender, Series series) =>
        OpenSeriesDetails(series, NavSection.Favorites);

    private void OnSeriesQuickReadRequested(object? sender, Series series) =>
        _ = QuickReadSeriesAsync(series);

    private void OnContinueReadingResumeRequested(object? sender, ContinueReadingItem item) =>
        _ = OpenReaderFromContinueReadingAsync(item);
}
