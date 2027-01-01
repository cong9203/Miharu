using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MangaDexDetailViewModel : ObservableObject, IDisposable
{
    [RelayCommand]
    private void ToggleSelectAllReadable()
    {
        bool anyUnselected = Chapters.Any(static c => c.IsReadable && !c.IsSelectedForBatch);
        foreach (MangaDexChapterItemViewModel item in Chapters)
        {
            if (item.IsReadable)
            {
                item.IsSelectedForBatch = anyUnselected;
            }
        }

        UpdateSelectionCount();
    }

    [RelayCommand]
    private async Task DownloadSelectedAsync()
    {
        if (IsBatchDownloading)
        {
            return;
        }

        List<MangaDexChapter> selected = Chapters
            .Where(static c => c.IsReadable && c.IsSelectedForBatch)
            .Select(static c => c.Chapter)
            .OrderBy(static c => c.SortOrderNumber)
            .ThenBy(static c => c.PublishAtUtc)
            .ToList();

        if (selected.Count == 0)
        {
            return;
        }

        IsBatchDownloading = true;
        IsBatchFeedbackError = false;
        BatchFeedbackText = string.Create(CultureInfo.InvariantCulture, $"Queueing {selected.Count} selected chapter(s)...");

        try
        {
            (int added, int duplicates) = await _downloadBridge
                .EnqueueChaptersBatchAsync(_manga, selected)
                .ConfigureAwait(true);

            foreach (MangaDexChapterItemViewModel item in Chapters)
            {
                item.IsSelectedForBatch = false;
            }

            UpdateSelectionCount();
            BatchFeedbackText = BuildBatchResultMessage(added, duplicates);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadSelectedAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue selected chapters: {ex.Message}";
        }
        finally
        {
            IsBatchDownloading = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAllAsync()
    {
        if (IsBatchDownloading)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _batchDownloadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsBatchDownloading = true;
        IsBatchFeedbackError = false;
        BatchFeedbackText = "Resolving all readable chapters...";

        try
        {
            AppSettings settings = _settingsService.Current;
            IReadOnlyList<MangaDexChapter> allReadable = await _apiClient
                .GetAllReadableChaptersAsync(
                    _manga.Id,
                    settings.MangaDexChapterLanguages,
                    settings.MangaDexContentRatings,
                    ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (IsDeduplicateEnabled)
            {
                string? preferredGroup = SelectedGroupFilter?.Value == AllGroupsValue
                    ? null
                    : SelectedGroupFilter?.Value;
                allReadable = MangaDexChapterDeduplicator.Deduplicate(
                    allReadable,
                    settings.MangaDexChapterLanguages,
                    preferredGroup,
                    ascending: true);
            }

            if (allReadable.Count == 0)
            {
                IsBatchFeedbackError = true;
                BatchFeedbackText = "No readable chapters matched your MangaDex language and rating settings.";
                return;
            }

            (int added, int duplicates) = await _downloadBridge
                .EnqueueChaptersBatchAsync(_manga, allReadable, ct)
                .ConfigureAwait(true);

            BatchFeedbackText = BuildBatchResultMessage(added, duplicates);
        }
        catch (OperationCanceledException)
        {
            // Cancelled on view exit.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadAllAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue all chapters: {ex.Message}";
        }
        finally
        {
            if (!_disposed)
            {
                IsBatchDownloading = false;
            }
        }
    }

    private async Task DownloadSingleChapterAsync(MangaDexChapter chapter)
    {
        try
        {
            await _downloadBridge.EnqueueChapterAsync(_manga, chapter, navigateIfAlreadyActive: true).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.DownloadSingleChapterAsync", ex, $"ChapterId={chapter.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not enqueue chapter: {ex.Message}";
        }
    }

    private void UpdateSelectionCount()
    {
        SelectedChapterCount = Chapters.Count(static c => c.IsReadable && c.IsSelectedForBatch);
    }

    private static string BuildBatchResultMessage(int added, int duplicates)
    {
        if (added > 0 && duplicates > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Added {added} chapter(s) to Downloader ({duplicates} already active).");
        }

        if (added > 0)
        {
            return added == 1
                ? "Added 1 chapter to Downloader."
                : string.Create(CultureInfo.InvariantCulture, $"Added {added} chapters to Downloader.");
        }

        return duplicates > 0
            ? "All selected chapters are already active in Downloader."
            : "No chapters were queued.";
    }
}
