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
    partial void OnIsChaptersAscendingChanged(bool value)
    {
        OnPropertyChanged(nameof(ChapterSortLabel));
        RebuildDisplayedChapters();
    }
    partial void OnIsDeduplicateEnabledChanged(bool value) => RebuildDisplayedChapters();
    partial void OnHideExternalChaptersChanged(bool value) => RebuildDisplayedChapters();
    partial void OnSelectedLanguageFilterChanged(SettingsOptionItem<string> value)
    {
        if (!_isUpdatingFilterOptions)
        {
            RebuildDisplayedChapters();
        }
    }
    partial void OnSelectedGroupFilterChanged(SettingsOptionItem<string> value)
    {
        if (!_isUpdatingFilterOptions)
        {
            RebuildDisplayedChapters();
        }
    }
    partial void OnIsLoadingChaptersChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyChaptersState));
    partial void OnIsLoadingRelatedMangaChanged(bool value) => OnPropertyChanged(nameof(ShowRelatedTabToggle));

    [RelayCommand]
    private void ToggleChapterSort() => IsChaptersAscending = !IsChaptersAscending;

    [RelayCommand]
    private Task RetryLoadChaptersAsync() => LoadChaptersAsync(reset: true);

    [RelayCommand]
    private void StartReading()
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0)
        {
            return;
        }

        (MangaDexChapter target, int startPage) = ResolveResumeTarget(playbackList);
        _openChapterInReader(_manga, playbackList, target, startPage);
    }

    [RelayCommand]
    private Task LoadMoreChaptersAsync()
    {
        if (IsLoadingChapters || IsLoadingMoreChapters || !HasMoreChapters)
        {
            return Task.CompletedTask;
        }

        return LoadChaptersAsync(reset: false);
    }

    private async Task LoadChaptersAsync(bool reset)
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _loadCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        if (reset)
        {
            _nextChapterOffset = 0;
            _allLoadedChapters.Clear();
            Chapters.Clear();
            HasMoreChapters = false;
            SelectedChapterCount = 0;
            OnPropertyChanged(nameof(HasChapters));
            OnPropertyChanged(nameof(HasLoadedAnyChapters));
            OnPropertyChanged(nameof(HasReadableChapters));
            OnPropertyChanged(nameof(ChapterCountBadgeText));
            IsLoadingChapters = true;
        }
        else
        {
            IsLoadingMoreChapters = true;
        }

        ErrorMessage = null;

        try
        {
            AppSettings settings = _settingsService.Current;
            int offset = reset ? 0 : _nextChapterOffset;

            MangaDexPagedResult<MangaDexChapter> result = await _apiClient.GetMangaChaptersAsync(
                mangaId: _manga.Id,
                languages: settings.MangaDexChapterLanguages,
                contentRatings: settings.MangaDexContentRatings,
                ascending: false,
                limit: ChapterPageSize,
                offset: offset,
                cancellationToken: ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            foreach (MangaDexChapter ch in result.Items)
            {
                if (!_allLoadedChapters.Any(existing => string.Equals(existing.Id, ch.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    _allLoadedChapters.Add(ch);
                }
            }

            TotalChapterCount = result.Total;
            _nextChapterOffset = result.Offset + result.Items.Count;
            HasMoreChapters = result.HasMore && result.Items.Count > 0;

            RefreshFilterOptions();
            RebuildDisplayedChapters();
            await SyncSavedUnreadCountAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Superseded by navigation away or retry.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.LoadChaptersAsync", ex, $"MangaId={_manga.Id}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Unable to load chapters while offline or unreachable ({ex.Message}).";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingChapters = false;
                IsLoadingMoreChapters = false;
                OnPropertyChanged(nameof(HasLoadedAnyChapters));
                OnPropertyChanged(nameof(ShowEmptyChaptersState));
            }
        }
    }

    private void RefreshFilterOptions()
    {
        _isUpdatingFilterOptions = true;
        try
        {
            string prevLang = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
            string prevGroup = SelectedGroupFilter?.Value ?? AllGroupsValue;

            LanguageFilterOptions.Clear();
            LanguageFilterOptions.Add(new SettingsOptionItem<string>(AllLanguagesValue, "All Languages"));
            foreach (string lang in _allLoadedChapters
                .Select(static c => MangaDexLanguage.NormalizeCode(c.TranslatedLanguage))
                .Where(static l => l.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static l => l, StringComparer.OrdinalIgnoreCase))
            {
                LanguageFilterOptions.Add(new SettingsOptionItem<string>(lang, MangaDexLanguage.GetDisplayLabel(lang)));
            }

            SelectedLanguageFilter = LanguageFilterOptions.FirstOrDefault(
                o => string.Equals(o.Value, prevLang, StringComparison.OrdinalIgnoreCase)) ?? LanguageFilterOptions[0];

            GroupFilterOptions.Clear();
            GroupFilterOptions.Add(new SettingsOptionItem<string>(AllGroupsValue, "All Groups"));
            foreach (string group in _allLoadedChapters
                .Select(static c => string.IsNullOrWhiteSpace(c.ScanlationGroup) ? "No Group" : c.ScanlationGroup.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static g => g, StringComparer.OrdinalIgnoreCase))
            {
                GroupFilterOptions.Add(new SettingsOptionItem<string>(group, group));
            }

            SelectedGroupFilter = GroupFilterOptions.FirstOrDefault(
                o => string.Equals(o.Value, prevGroup, StringComparison.OrdinalIgnoreCase)) ?? GroupFilterOptions[0];
        }
        finally
        {
            _isUpdatingFilterOptions = false;
        }
    }

    private void RebuildDisplayedChapters()
    {
        if (_disposed)
        {
            return;
        }

        string langFilter = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
        string groupFilter = SelectedGroupFilter?.Value ?? AllGroupsValue;
        IEnumerable<MangaDexChapter> query = _allLoadedChapters;

        if (!string.Equals(langFilter, AllLanguagesValue, StringComparison.Ordinal))
        {
            query = query.Where(c => string.Equals(
                MangaDexLanguage.NormalizeCode(c.TranslatedLanguage),
                langFilter,
                StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(groupFilter, AllGroupsValue, StringComparison.Ordinal))
        {
            query = query.Where(c => string.Equals(
                string.IsNullOrWhiteSpace(c.ScanlationGroup) ? "No Group" : c.ScanlationGroup.Trim(),
                groupFilter,
                StringComparison.OrdinalIgnoreCase));
        }

        if (HideExternalChapters)
        {
            query = query.Where(static c => !c.IsExternalOnly);
        }

        IReadOnlyList<MangaDexChapter> finalChapters;
        if (IsDeduplicateEnabled)
        {
            string? preferredGroup = string.Equals(groupFilter, AllGroupsValue, StringComparison.Ordinal)
                ? null
                : groupFilter;
            finalChapters = MangaDexChapterDeduplicator.Deduplicate(
                query,
                _settingsService.Current.MangaDexChapterLanguages,
                preferredGroup,
                ascending: IsChaptersAscending);
        }
        else
        {
            List<MangaDexChapter> sorted = [.. query];
            sorted.Sort((a, b) => MangaDexChapterDeduplicator.CompareReadingOrder(a, b, IsChaptersAscending));
            finalChapters = sorted;
        }

        Chapters.Clear();
        foreach (MangaDexChapter chapter in finalChapters)
        {
            DownloadJobStatus? status = _downloadBridge.GetChapterDownloadStatus(chapter.Id);
            _progressByChapterId.TryGetValue(chapter.Id, out MangaDexReadingProgress? prog);
            Chapters.Add(new MangaDexChapterItemViewModel(
                chapter: chapter,
                initialDownloadStatus: status,
                initialProgress: prog,
                readAction: OpenChapterInReader,
                downloadAction: DownloadSingleChapterAsync,
                openExternalAction: OpenExternalUrl,
                toggleReadAction: ToggleChapterReadAsync,
                markPreviousReadAction: MarkPreviousChaptersAsReadAsync,
                selectionChangedCallback: UpdateSelectionCount));
        }

        UpdateSelectionCount();
        UpdatePrimaryReadButtonLabel();
        OnPropertyChanged(nameof(HasChapters));
        OnPropertyChanged(nameof(HasReadableChapters));
        OnPropertyChanged(nameof(ChapterCountBadgeText));
        OnPropertyChanged(nameof(SelectAllLabel));
        OnPropertyChanged(nameof(ShowEmptyChaptersState));
    }

    private void OpenChapterInReader(MangaDexChapter clickedChapter)
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0)
        {
            return;
        }

        MangaDexChapter target = playbackList.FirstOrDefault(c => string.Equals(c.Id, clickedChapter.Id, StringComparison.OrdinalIgnoreCase))
                                 ?? playbackList[0];

        int startPage = 0;
        if (_progressByChapterId.TryGetValue(target.Id, out MangaDexReadingProgress? prog) &&
            !prog.IsCompleted && prog.LastPageIndex > 0 && target.PageCount > 0)
        {
            startPage = Math.Clamp(prog.LastPageIndex, 0, target.PageCount - 1);
        }

        _openChapterInReader(_manga, playbackList, target, startPage);
    }

    private List<MangaDexChapter> GetAscendingReadablePlaybackChapters()
    {
        IEnumerable<MangaDexChapter> readable = Chapters
            .Where(static c => c.IsReadable)
            .Select(static c => c.Chapter);

        if (IsDeduplicateEnabled)
        {
            string? preferredGroup = SelectedGroupFilter?.Value == AllGroupsValue
                ? null
                : SelectedGroupFilter?.Value;
            return [.. MangaDexChapterDeduplicator.Deduplicate(
                readable,
                _settingsService.Current.MangaDexChapterLanguages,
                preferredGroup,
                ascending: true)];
        }

        List<MangaDexChapter> ordered = [.. readable];
        ordered.Sort((a, b) => MangaDexChapterDeduplicator.CompareReadingOrder(a, b, ascending: true));
        return ordered;
    }

    private (MangaDexChapter Target, int StartPage) ResolveResumeTarget(List<MangaDexChapter> ascendingReadable)
    {
        // 1. Prefer the most recently updated in-progress chapter.
        MangaDexChapter? bestInProgress = null;
        MangaDexReadingProgress? bestInProgressProg = null;

        foreach (MangaDexChapter ch in ascendingReadable)
        {
            if (_progressByChapterId.TryGetValue(ch.Id, out MangaDexReadingProgress? prog) &&
                !prog.IsCompleted && prog.LastPageIndex > 0)
            {
                if (bestInProgressProg is null || prog.UpdatedAtUtc > bestInProgressProg.UpdatedAtUtc)
                {
                    bestInProgress = ch;
                    bestInProgressProg = prog;
                }
            }
        }

        if (bestInProgress is not null && bestInProgressProg is not null)
        {
            int page = bestInProgress.PageCount > 0
                ? Math.Clamp(bestInProgressProg.LastPageIndex, 0, bestInProgress.PageCount - 1)
                : bestInProgressProg.LastPageIndex;
            return (bestInProgress, page);
        }

        // 2. Otherwise pick the first unread chapter after the highest completed chapter.
        int highestCompletedIndex = -1;
        for (int i = 0; i < ascendingReadable.Count; i++)
        {
            if (_progressByChapterId.TryGetValue(ascendingReadable[i].Id, out MangaDexReadingProgress? prog) &&
                prog.IsCompleted)
            {
                highestCompletedIndex = i;
            }
        }

        if (highestCompletedIndex >= 0 && highestCompletedIndex + 1 < ascendingReadable.Count)
        {
            return (ascendingReadable[highestCompletedIndex + 1], 0);
        }

        return (ascendingReadable[0], 0);
    }

    private void UpdatePrimaryReadButtonLabel()
    {
        List<MangaDexChapter> playbackList = GetAscendingReadablePlaybackChapters();
        if (playbackList.Count == 0 || _progressByChapterId.Count == 0)
        {
            PrimaryReadButtonLabel = "Start Reading";
            return;
        }

        bool hasAnyReadOrProgress = playbackList.Any(c =>
            _progressByChapterId.TryGetValue(c.Id, out MangaDexReadingProgress? p) &&
            (p.IsCompleted || p.LastPageIndex > 0));

        if (!hasAnyReadOrProgress)
        {
            PrimaryReadButtonLabel = "Start Reading";
            return;
        }

        (MangaDexChapter target, _) = ResolveResumeTarget(playbackList);
        PrimaryReadButtonLabel = $"Continue {target.ShortChapterLabel}";
    }

    private async Task ToggleChapterReadAsync(MangaDexChapterItemViewModel item)
    {
        bool markCompleted = !item.IsCompleted;
        try
        {
            await _storageRepository.SetChaptersCompletedAsync(
                _manga.Id,
                [(item.Chapter.Id, item.Chapter.PageCount)],
                markCompleted).ConfigureAwait(true);

            MangaDexReadingProgress updated = new(
                MangaId: _manga.Id,
                ChapterId: item.Chapter.Id,
                LastPageIndex: markCompleted && item.Chapter.PageCount > 0 ? item.Chapter.PageCount - 1 : 0,
                TotalPages: item.Chapter.PageCount,
                IsCompleted: markCompleted,
                UpdatedAtUtc: DateTimeOffset.UtcNow);

            _progressByChapterId[item.Chapter.Id] = updated;
            item.ApplyProgress(updated);

            UpdatePrimaryReadButtonLabel();
            await SyncSavedUnreadCountAsync().ConfigureAwait(true);
            _syncBus.NotifyReadingProgressChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleChapterReadAsync", ex, $"ChapterId={item.Chapter.Id}");
        }
    }

    private async Task MarkPreviousChaptersAsReadAsync(MangaDexChapterItemViewModel anchor)
    {
        try
        {
            string langFilter = SelectedLanguageFilter?.Value ?? AllLanguagesValue;
            IEnumerable<MangaDexChapter> scope = _allLoadedChapters;

            if (!string.Equals(langFilter, AllLanguagesValue, StringComparison.Ordinal))
            {
                scope = scope.Where(c => string.Equals(
                    MangaDexLanguage.NormalizeCode(c.TranslatedLanguage),
                    langFilter,
                    StringComparison.OrdinalIgnoreCase));
            }

            // Deduplication-safe: mark ALL releases within the active language filter whose logical
            // chapter number is strictly earlier than the anchor (or the exact same chapter order with
            // an earlier publish timestamp when both lack distinct chapter numbers).
            string anchorKey = MangaDexChapterDeduplicator.BuildDeduplicationKey(anchor.Chapter);
            double anchorOrder = anchor.Chapter.SortOrderNumber;
            bool anchorHasNumber = !string.IsNullOrWhiteSpace(anchor.Chapter.ChapterNumber);

            var batch = new List<(string ChapterId, int TotalPages)>();
            foreach (MangaDexChapter ch in scope)
            {
                bool isEarlier;
                if (string.Equals(MangaDexChapterDeduplicator.BuildDeduplicationKey(ch), anchorKey, StringComparison.Ordinal))
                {
                    isEarlier = false;
                }
                else if (anchorHasNumber && !string.IsNullOrWhiteSpace(ch.ChapterNumber))
                {
                    isEarlier = ch.SortOrderNumber < anchorOrder;
                }
                else
                {
                    isEarlier = MangaDexChapterDeduplicator.CompareReadingOrder(ch, anchor.Chapter, ascending: true) < 0;
                }

                if (isEarlier)
                {
                    batch.Add((ch.Id, ch.PageCount));
                }
            }

            if (batch.Count == 0)
            {
                return;
            }

            await _storageRepository.SetChaptersCompletedAsync(_manga.Id, batch, isCompleted: true)
                .ConfigureAwait(true);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var markedIds = new HashSet<string>(batch.Select(static b => b.ChapterId), StringComparer.OrdinalIgnoreCase);
            foreach ((string chId, int totalPages) in batch)
            {
                _progressByChapterId[chId] = new MangaDexReadingProgress(
                    MangaId: _manga.Id,
                    ChapterId: chId,
                    LastPageIndex: totalPages > 0 ? totalPages - 1 : 0,
                    TotalPages: totalPages,
                    IsCompleted: true,
                    UpdatedAtUtc: now);
            }

            foreach (MangaDexChapterItemViewModel row in Chapters)
            {
                if (markedIds.Contains(row.Chapter.Id))
                {
                    row.ApplyProgress(_progressByChapterId[row.Chapter.Id]);
                }
            }

            UpdatePrimaryReadButtonLabel();
            await SyncSavedUnreadCountAsync().ConfigureAwait(true);
            _syncBus.NotifyReadingProgressChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.MarkPreviousChaptersAsReadAsync", ex, $"ChapterId={anchor.Chapter.Id}");
        }
    }

    private async Task SyncSavedUnreadCountAsync(CancellationToken ct = default)
    {
        if (!IsSaved || _allLoadedChapters.Count == 0)
        {
            return;
        }

        int unreadCount = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
            _allLoadedChapters,
            _progressByChapterId,
            _settingsService.Current.MangaDexChapterLanguages);

        await _storageRepository.UpdateSavedMangaUnreadCountAsync(_manga.Id, unreadCount, ct).ConfigureAwait(true);
    }
}
