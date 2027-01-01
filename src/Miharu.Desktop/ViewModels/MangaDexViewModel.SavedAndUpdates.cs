using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MangaDexViewModel : SectionViewModelBase, IDisposable
{
    [RelayCommand]
    private void CancelUpdateCheck() => CancelActiveUpdateCheck();

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (_disposed || IsCheckingUpdates)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _updateCheckCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsCheckingUpdates = true;
        ErrorMessage = null;

        try
        {
            IReadOnlyList<MangaDexSavedMangaRecord> savedList = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (savedList.Count == 0)
            {
                UpdateCheckStatusText = "No saved manga to check.";
                return;
            }

            AppSettings settings = _settingsService.Current;
            IReadOnlyList<string> languages = settings.MangaDexChapterLanguages;
            IReadOnlyList<string> ratings = settings.MangaDexContentRatings;
            DateTimeOffset checkedAt = DateTimeOffset.UtcNow;

            int checkedCount = 0;
            int errorCount = 0;
            int totalNewChapters = 0;
            int totalAutoQueued = 0;

            for (int i = 0; i < savedList.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                MangaDexSavedMangaRecord saved = savedList[i];
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Checking {i + 1} / {savedList.Count}: {saved.Title}");

                try
                {
                    IReadOnlySet<string> previousCachedIds = await _storageRepository
                        .GetUpdateChapterIdsForMangaAsync(saved.MangaId, ct)
                        .ConfigureAwait(true);

                    bool isFirstCheck = saved.LastCheckedAtUtc is null && previousCachedIds.Count == 0;

                    MangaDexPagedResult<MangaDexChapter> feed = await _apiClient
                        .GetMangaChaptersAsync(
                            mangaId: saved.MangaId,
                            languages: languages,
                            contentRatings: ratings,
                            ascending: false,
                            limit: UpdatesCheckLimitPerManga,
                            offset: 0,
                            cancellationToken: ct)
                        .ConfigureAwait(true);

                    IReadOnlyDictionary<string, MangaDexReadingProgress> progressMap = await _storageRepository
                        .GetReadingProgressForMangaAsync(saved.MangaId, ct)
                        .ConfigureAwait(true);

                    int unreadCount = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                        feed.Items,
                        progressMap,
                        languages);

                    IReadOnlyList<MangaDexChapter> dedupDesc = MangaDexChapterDeduplicator.Deduplicate(
                        feed.Items,
                        languages,
                        ascending: false);

                    // Count newly discovered unread non-external chapters across checked titles.
                    IReadOnlyList<MangaDexChapter> newCandidates = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                        chapters: feed.Items,
                        progressByChapterId: progressMap,
                        preferredLanguages: languages,
                        isAlreadyInQueueOrCompleted: _ => false,
                        onlyNewlyDiscovered: true,
                        previousCachedChapterIds: previousCachedIds,
                        firstCheckBaselineUtc: isFirstCheck ? saved.SavedAtUtc : null);
                    totalNewChapters += newCandidates.Count;

                    if (settings.MangaDexAutoDownloadUpdates && saved.AutoDownloadUpdates)
                    {
                        IReadOnlyList<MangaDexChapter> toAutoQueue = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                            chapters: feed.Items,
                            progressByChapterId: progressMap,
                            preferredLanguages: languages,
                            isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null,
                            onlyNewlyDiscovered: true,
                            previousCachedChapterIds: previousCachedIds,
                            firstCheckBaselineUtc: isFirstCheck ? saved.SavedAtUtc : null);

                        if (toAutoQueue.Count > 0)
                        {
                            (int added, _) = await _downloadBridge
                                .EnqueueChaptersBatchAsync(saved.ToMangaDexManga(), toAutoQueue, ct)
                                .ConfigureAwait(true);
                            totalAutoQueued += added;
                        }
                    }

                    // Always persist LastCheckedAtUtc even when 0 new chapters were found so subsequent
                    // checks transition cleanly past the first-check SavedAtUtc baseline.
                    MangaDexChapter? latest = dedupDesc.Count > 0 ? dedupDesc[0] : null;
                    await _storageRepository.UpdateSavedMangaCheckStateAsync(
                        mangaId: saved.MangaId,
                        lastCheckedAtUtc: checkedAt,
                        latestChapterId: latest?.Id,
                        latestChapterNumber: latest?.ChapterNumber,
                        latestChapterTitle: latest?.Title,
                        latestChapterPublishAtUtc: latest?.PublishAtUtc,
                        unreadCount: unreadCount,
                        cancellationToken: ct).ConfigureAwait(true);

                    var updateEntries = dedupDesc
                        .OrderByDescending(static c => c.PublishAtUtc)
                        .Take(MaxStoredUpdatesPerManga)
                        .Select(c => new MangaDexUpdateEntry(
                            ChapterId: c.Id,
                            MangaId: saved.MangaId,
                            MangaTitle: saved.Title,
                            MangaCoverUrl: saved.CoverUrl,
                            Volume: c.Volume,
                            ChapterNumber: c.ChapterNumber,
                            ChapterTitle: c.Title,
                            TranslatedLanguage: c.TranslatedLanguage,
                            ScanlationGroup: c.ScanlationGroup,
                            PageCount: c.PageCount,
                            ExternalUrl: c.ExternalUrl,
                            PublishAtUtc: c.PublishAtUtc,
                            CheckedAtUtc: checkedAt))
                        .ToList();

                    await _storageRepository.ReplaceUpdatesForMangaAsync(saved.MangaId, updateEntries, ct)
                        .ConfigureAwait(true);

                    checkedCount++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errorCount++;
                    CrashLogger.LogException("MangaDexViewModel.CheckUpdatesAsync.Item", ex, $"MangaId={saved.MangaId}");
                }
            }

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (totalAutoQueued > 0)
            {
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Found {totalNewChapters} new {(totalNewChapters == 1 ? "chapter" : "chapters")} · {totalAutoQueued} queued for download");
            }
            else if (totalNewChapters > 0)
            {
                UpdateCheckStatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Found {totalNewChapters} new {(totalNewChapters == 1 ? "chapter" : "chapters")} · {DateTimeOffset.Now:HH:mm}");
            }
            else
            {
                UpdateCheckStatusText = errorCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} / {savedList.Count} ({errorCount} failed).")
                    : string.Create(CultureInfo.InvariantCulture, $"Checked {checkedCount} saved {(checkedCount == 1 ? "title" : "titles")} · {DateTimeOffset.Now:HH:mm}");
            }

            _syncBus.NotifyUpdatesFeedChanged();
            _syncBus.NotifySavedMangaChanged();

            if (IsUpdatesSelected)
            {
                await LoadUpdatesFromCacheAsync(ct).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed)
            {
                UpdateCheckStatusText = "Update check cancelled.";
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.CheckUpdatesAsync", ex);
            if (!_disposed)
            {
                ErrorMessage = $"Could not check updates: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsCheckingUpdates = false;
                OnPropertyChanged(nameof(CanDownloadNewUpdates));
            }
        }
    }

    [RelayCommand]
    private async Task DownloadNewUpdatesAsync()
    {
        if (_disposed || IsCheckingUpdates || IsDownloadingNewUpdates || UpdateItems.Count == 0)
        {
            return;
        }

        IsDownloadingNewUpdates = true;
        OnPropertyChanged(nameof(CanDownloadNewUpdates));

        try
        {
            IReadOnlyList<string> languages = _settingsService.Current.MangaDexChapterLanguages;
            int totalAdded = 0;
            int totalSkipped = 0;

            var grouped = UpdateItems
                .Select(static item => item.Entry)
                .GroupBy(static e => e.MangaId, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (IGrouping<string, MangaDexUpdateEntry> group in grouped)
            {
                MangaDexSavedMangaRecord? saved = await _storageRepository
                    .GetSavedMangaByIdAsync(group.Key)
                    .ConfigureAwait(true);
                if (saved is null)
                {
                    continue;
                }

                IReadOnlyDictionary<string, MangaDexReadingProgress> progressMap = await _storageRepository
                    .GetReadingProgressForMangaAsync(group.Key)
                    .ConfigureAwait(true);

                IReadOnlyList<MangaDexChapter> chapters = group
                    .Select(static e => e.ToMangaDexChapter())
                    .ToList();

                IReadOnlyList<MangaDexChapter> toDownload = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                    chapters: chapters,
                    progressByChapterId: progressMap,
                    preferredLanguages: languages,
                    isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null);

                if (toDownload.Count == 0)
                {
                    continue;
                }

                (int added, int duplicates) = await _downloadBridge
                    .EnqueueChaptersBatchAsync(saved.ToMangaDexManga(), toDownload)
                    .ConfigureAwait(true);
                totalAdded += added;
                totalSkipped += duplicates;
            }

            RefreshPendingDownloadableUpdatesCount();

            if (totalAdded > 0)
            {
                UpdateCheckStatusText = totalSkipped > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Queued {totalAdded} {(totalAdded == 1 ? "chapter" : "chapters")} ({totalSkipped} already active).")
                    : string.Create(CultureInfo.InvariantCulture, $"Queued {totalAdded} {(totalAdded == 1 ? "chapter" : "chapters")} for download.");
            }
            else
            {
                UpdateCheckStatusText = "No new unread chapters to download.";
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.DownloadNewUpdatesAsync", ex);
            ErrorMessage = $"Could not queue updates: {ex.Message}";
        }
        finally
        {
            if (!_disposed)
            {
                IsDownloadingNewUpdates = false;
                OnPropertyChanged(nameof(CanDownloadNewUpdates));
            }
        }
    }

    private async Task LoadSavedAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();
        Items.Clear();
        CanLoadMore = false;
        ErrorMessage = null;
        IsLoading = true;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowEmptyState));

        try
        {
            IReadOnlyList<MangaDexSavedMangaRecord> savedRecords = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            var filterQuery = new MangaDexBrowseQuery(
                TitleQuery: string.IsNullOrWhiteSpace(ActiveSearchQuery) ? null : ActiveSearchQuery.Trim(),
                Status: _filterStatus,
                ContentRatings: _filterContentRatingsOverride);

            IEnumerable<MangaDexSavedMangaRecord> filtered = savedRecords
                .Where(r => filterQuery.MatchesSavedRecord(r));

            IReadOnlyList<MangaDexSavedMangaRecord> sorted = MangaDexBrowseQuery.SortSavedRecords(
                filtered,
                ActiveSavedSortField,
                ActiveSortDirection);

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexSavedMangaRecord rec in sorted)
            {
                Items.Add(new MangaDexCardViewModel(
                    manga: rec.ToMangaDexManga(),
                    imageLoader: _imageLoader,
                    openDetail: _openMangaDetail,
                    isSmallViewMode: isSmall,
                    isSaved: true,
                    unreadCount: rec.SafeUnreadCount,
                    toggleSaveAsync: ToggleSaveFromCardAsync));
            }

            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadSavedAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load saved MangaDex titles: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    private async Task LoadUpdatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();
        ErrorMessage = null;
        IsLoading = true;
        CanLoadMore = false;
        OnPropertyChanged(nameof(ShowLoadMoreButton));
        OnPropertyChanged(nameof(ShowEmptyState));

        try
        {
            await LoadUpdatesFromCacheAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadUpdatesAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load cached updates: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    private async Task LoadUpdatesFromCacheAsync(CancellationToken ct)
    {
        IReadOnlyList<MangaDexUpdateEntry> entries = await _storageRepository
            .GetRecentUpdatesAsync(limit: 150, ct)
            .ConfigureAwait(true);

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        var completedByManga = new Dictionary<string, IReadOnlyDictionary<string, MangaDexReadingProgress>>(StringComparer.OrdinalIgnoreCase);
        foreach (string mangaId in entries.Select(static e => e.MangaId).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            completedByManga[mangaId] = await _storageRepository
                .GetReadingProgressForMangaAsync(mangaId, ct)
                .ConfigureAwait(true);
        }

        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        UpdateItems.Clear();
        foreach (MangaDexUpdateEntry entry in entries)
        {
            bool isCompleted = completedByManga.TryGetValue(entry.MangaId, out var map) &&
                               map.TryGetValue(entry.ChapterId, out MangaDexReadingProgress? prog) &&
                               prog.IsCompleted;

            UpdateItems.Add(new MangaDexUpdateItemViewModel(
                entry: entry,
                isCompleted: isCompleted,
                imageLoader: _imageLoader,
                openMangaAction: entry => _ = OpenMangaFromUpdateAsync(entry),
                readChapterAction: _openUpdateChapterInReader,
                openExternalAction: OpenExternalUrl));
        }

        if (entries.Count > 0 && !IsCheckingUpdates)
        {
            DateTimeOffset latestCheck = entries.Max(static e => e.CheckedAtUtc).ToLocalTime();
            UpdateCheckStatusText = $"Last checked {latestCheck:yyyy-MM-dd HH:mm}";
        }

        RefreshPendingDownloadableUpdatesCount();
        OnPropertyChanged(nameof(HasUpdateItems));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    private void RefreshPendingDownloadableUpdatesCount()
    {
        if (UpdateItems.Count == 0)
        {
            PendingDownloadableUpdatesCount = 0;
            return;
        }

        IReadOnlyList<string> languages = _settingsService.Current.MangaDexChapterLanguages;
        int count = 0;

        foreach (IGrouping<string, MangaDexUpdateItemViewModel> group in UpdateItems.GroupBy(static i => i.Entry.MangaId, StringComparer.OrdinalIgnoreCase))
        {
            var progressMap = new Dictionary<string, MangaDexReadingProgress>(StringComparer.OrdinalIgnoreCase);
            var chapters = new List<MangaDexChapter>();

            foreach (MangaDexUpdateItemViewModel item in group)
            {
                chapters.Add(item.Entry.ToMangaDexChapter());
                if (item.IsCompleted)
                {
                    progressMap[item.Entry.ChapterId] = new MangaDexReadingProgress(
                        item.Entry.MangaId,
                        item.Entry.ChapterId,
                        LastPageIndex: 0,
                        TotalPages: Math.Max(0, item.Entry.PageCount),
                        IsCompleted: true,
                        UpdatedAtUtc: DateTimeOffset.UtcNow);
                }
            }

            IReadOnlyList<MangaDexChapter> downloadable = MangaDexUpdateAutoQueueSelector.SelectDownloadableChapters(
                chapters: chapters,
                progressByChapterId: progressMap,
                preferredLanguages: languages,
                isAlreadyInQueueOrCompleted: chId => _downloadBridge.GetChapterDownloadStatus(chId) is not null);
            count += downloadable.Count;
        }

        PendingDownloadableUpdatesCount = count;
    }

    private async Task ToggleSaveFromCardAsync(MangaDexCardViewModel card)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (card.IsSaved)
            {
                await _storageRepository.UnsaveMangaAsync(card.Manga.Id).ConfigureAwait(true);
                card.IsSaved = false;
                card.UnreadCount = 0;
            }
            else
            {
                var record = MangaDexSavedMangaRecord.FromManga(card.Manga, DateTimeOffset.UtcNow);
                await _storageRepository.SaveMangaAsync(record).ConfigureAwait(true);
                card.IsSaved = true;
            }

            _syncBus.NotifySavedMangaChanged(card.Manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.ToggleSaveFromCardAsync", ex, $"MangaId={card.Manga.Id}");
            ErrorMessage = $"Could not update saved state: {ex.Message}";
        }
    }

    private async Task OpenMangaFromUpdateAsync(MangaDexUpdateEntry entry)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            MangaDexSavedMangaRecord? saved = await _storageRepository
                .GetSavedMangaByIdAsync(entry.MangaId)
                .ConfigureAwait(true);

            if (_disposed)
            {
                return;
            }

            MangaDexManga manga = saved?.ToMangaDexManga() ?? new MangaDexManga(
                Id: entry.MangaId,
                Title: entry.MangaTitle,
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            _openMangaDetail(manga);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.OpenMangaFromUpdateAsync", ex, $"MangaId={entry.MangaId}");
        }
    }
}
