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
    public void SyncFullscreenState(bool isFullscreen)
    {
        IsFullscreen = isFullscreen;
        ActiveReader?.SyncFullscreenState(isFullscreen);
    }

    /// <summary>
    /// Flushes reading progress and disposes the active reader session asynchronously.
    /// Safe to invoke from <see cref="MainWindow"/> close handling without blocking the UI thread.
    /// </summary>
    public async Task CloseActiveReaderAsync()
    {
        ReaderViewModel? reader = ActiveReader;
        if (reader is null)
        {
            return;
        }

        ActiveReader = null;
        await reader.DisposeAsync().ConfigureAwait(true);
    }

    /// <summary>

    private async Task QuickReadSeriesAsync(Series series)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(series.Id).ConfigureAwait(true);
            if (snapshot is null || snapshot.Chapters.Count == 0 || _disposed)
            {
                OpenSeriesDetails(series, SelectedSection);
                return;
            }

            List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
            Chapter? mostRecentInProgress = null;
            ReadingProgress? mostRecentInProgressData = null;
            int highestCompletedIndex = -1;

            for (int i = 0; i < orderedChapters.Count; i++)
            {
                Chapter chapter = orderedChapters[i];
                if (snapshot.ProgressByChapter.TryGetValue(chapter.Id, out ReadingProgress? progress))
                {
                    if (progress.IsCompleted)
                    {
                        highestCompletedIndex = i;
                    }
                    else if (mostRecentInProgressData is null || progress.LastReadAtUtc > mostRecentInProgressData.LastReadAtUtc)
                    {
                        mostRecentInProgress = chapter;
                        mostRecentInProgressData = progress;
                    }
                }
            }

            Chapter targetChapter;
            int startPageIndex;
            ReadingProgress? targetProgress;

            if (mostRecentInProgress is not null && mostRecentInProgressData is not null)
            {
                targetChapter = mostRecentInProgress;
                int totalPages = Math.Max(mostRecentInProgress.PageCount, mostRecentInProgressData.TotalPages);
                startPageIndex = totalPages > 0
                    ? Math.Clamp(mostRecentInProgressData.CurrentPageIndex, 0, totalPages - 1)
                    : Math.Max(0, mostRecentInProgressData.CurrentPageIndex);
                targetProgress = mostRecentInProgressData;
            }
            else if (highestCompletedIndex >= 0 && highestCompletedIndex + 1 < orderedChapters.Count)
            {
                targetChapter = orderedChapters[highestCompletedIndex + 1];
                startPageIndex = 0;
                snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out targetProgress);
            }
            else
            {
                targetChapter = orderedChapters[0];
                startPageIndex = 0;
                snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out targetProgress);
            }

            await OpenReaderInternalAsync(
                snapshot.Series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                targetProgress,
                returnToSeriesDetails: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.QuickReadSeriesAsync", ex, $"SeriesId={series.Id}");
        }
    }

    private void OpenReaderFromSeriesDetails(
        Series series,
        IReadOnlyList<Chapter> orderedChapters,
        Chapter targetChapter,
        int startPageIndex,
        ReadingProgress? existingProgress)
    {
        _ = OpenReaderInternalAsync(
            series,
            orderedChapters,
            targetChapter,
            startPageIndex,
            existingProgress,
            returnToSeriesDetails: true);
    }

    private async Task OpenReaderFromContinueReadingAsync(ContinueReadingItem item)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(item.Series.Id).ConfigureAwait(true);
            if (snapshot is null || snapshot.Chapters.Count == 0 || _disposed)
            {
                return;
            }

            List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
            Chapter targetChapter = orderedChapters.FirstOrDefault(c => c.Id == item.Chapter.Id) ?? orderedChapters[0];
            int totalPages = Math.Max(targetChapter.PageCount, item.Progress.TotalPages);
            int startPageIndex = totalPages > 0
                ? Math.Clamp(item.Progress.CurrentPageIndex, 0, totalPages - 1)
                : Math.Max(0, item.Progress.CurrentPageIndex);

            await OpenReaderInternalAsync(
                snapshot.Series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                item.Progress,
                returnToSeriesDetails: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenReaderFromContinueReadingAsync", ex, $"SeriesId={item.Series.Id}");
        }
    }

    /// <summary>
    /// Stores CLI launch arguments received before the database finishes initializing so startup
    /// auto-resume is skipped in favor of the explicit Open With / CLI target.
    /// </summary>
    public void SetPendingStartupArguments(IReadOnlyList<string> args)
    {
        _pendingStartupArgs = args is { Count: > 0 } ? [.. args] : [];
    }

    /// <summary>
    /// Updates the full-window Drag-and-Drop overlay copy based on classified drag targets.
    /// </summary>
    public void UpdateDragPreview(LaunchBatchClassification classification)
    {
        if (!classification.HasAnySupported)
        {
            ClearDragPreview();
            return;
        }

        if (classification.HasLocalTargets)
        {
            string firstPath = classification.LocalPaths[0];
            string displayName = Path.GetFileName(firstPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = firstPath;
            }

            DragOverlayIcon = Directory.Exists(firstPath) ? MiharuIconKind.FolderOpen : MiharuIconKind.BookOpenText;
            DragOverlayTitle = "Drop to read immediately";
            DragOverlaySubtitle = displayName;
        }
        else
        {
            DragOverlayIcon = MiharuIconKind.DownloadSimple;
            DragOverlayTitle = classification.Urls.Count == 1
                ? "Drop link to add to Downloader"
                : $"Drop {classification.Urls.Count} links to add to Downloader";
            DragOverlaySubtitle = classification.Urls.Count == 1
                ? classification.Urls[0].SiteName
                : "Queue all supported links in Downloader";
        }

        IsDragOverlayVisible = true;
    }

    /// <summary>
    /// Resets per-session drag classification state and clears the overlay preview.
    /// </summary>
    public void BeginDragSession()
    {
        _dragDropCoordinator.Reset();
    }

    /// <summary>
    /// Ends the active drag session, clearing cached classification state and hiding the overlay preview.
    /// </summary>
    public void EndDragSession()
    {
        _dragDropCoordinator.Reset();
        ClearDragPreview();
    }

    /// <summary>
    /// Classifies the active drag payload once per session via <see cref="DragDropSessionCoordinator"/>,
    /// updates the overlay preview, and returns whether any supported target was detected.
    /// </summary>
    public bool HandleDragOver(Func<IReadOnlyList<string>> getFilePaths, Func<string?> getFallbackText)
    {
        LaunchBatchClassification classification = _dragDropCoordinator.ClassifyDragOver(getFilePaths, getFallbackText);
        if (classification.HasAnySupported)
        {
            UpdateDragPreview(classification);
            return true;
        }

        ClearDragPreview();
        return false;
    }

    /// <summary>
    /// Finalizes a drop payload via <see cref="DragDropSessionCoordinator"/>, clears the overlay preview,
    /// and routes supported local files or URLs.
    /// </summary>
    public void HandleDrop(IReadOnlyList<string> filePaths, Func<string?> getFallbackText)
    {
        LaunchBatchClassification classification = _dragDropCoordinator.ResolveDrop(filePaths, getFallbackText);
        ClearDragPreview();
        if (classification.HasAnySupported)
        {
            RouteClassifiedLaunchBatch(classification);
        }
    }

    /// <summary>
    /// Hides the full-window Drag-and-Drop overlay.
    /// </summary>
    public void ClearDragPreview() => IsDragOverlayVisible = false;

    /// <summary>
    /// Routes CLI arguments, forwarded single-instance IPC payloads, or dropped files/folders/URLs.
    /// Local comic/PDF/image folders open directly in an ad-hoc Reader session (zero SQLite writes);
    /// all HTTP/HTTPS URLs unconditionally navigate to <c>DownloaderView</c> and enqueue.
    /// </summary>
    public void HandleExternalArguments(IReadOnlyList<string>? rawArgs)
    {
        if (_disposed || rawArgs is null || rawArgs.Count == 0)
        {
            return;
        }

        LaunchBatchClassification classification = LaunchTargetClassifier.ClassifyArguments(rawArgs);
        if (!classification.HasAnySupported)
        {
            return;
        }

        RouteClassifiedLaunchBatch(classification);
    }

    private void RouteClassifiedLaunchBatch(LaunchBatchClassification classification)
    {
        if (_disposed)
        {
            return;
        }

        if (classification.HasLocalTargets)
        {
            _ = OpenAdHocLocalPathAsync(classification.LocalPaths[0]);
            if (classification.HasUrls)
            {
                string[] urls = classification.Urls.Select(static u => u.CanonicalUrl).ToArray();
                _ = DownloaderSection.EnqueueExternalUrlsAsync(urls);
            }

            return;
        }

        if (classification.HasUrls)
        {
            CloseTransientOverlays();
            if (IsInReaderMode)
            {
                _ = ExitReaderToSectionAsync(NavSection.Downloader);
            }
            else
            {
                SelectSection(NavSection.Downloader);
            }

            string[] urls = classification.Urls.Select(static u => u.CanonicalUrl).ToArray();
            _ = DownloaderSection.EnqueueExternalUrlsAsync(urls);
        }
    }

    /// <summary>
    /// Opens a local archive (<c>.cbz</c>/<c>.zip</c>/<c>.cbr</c>/<c>.cb7</c>), <c>.pdf</c>, or image folder
    /// directly in <c>ReaderView</c> without inserting into SQLite Library tables, reading progress,
    /// per-item settings, or last-read state (uses Global Reader Settings).
    /// </summary>
    public async Task OpenAdHocLocalPathAsync(string rawPath)
    {
        if (_disposed)
        {
            return;
        }

        string path = LaunchTargetClassifier.SanitizePathArgument(rawPath);
        LaunchTargetKind kind = LaunchTargetClassifier.ClassifyLocalPath(path);
        if (kind == LaunchTargetKind.Unsupported)
        {
            return;
        }

        try
        {
            CloseTransientOverlays();
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            bool isDirectory = kind == LaunchTargetKind.LocalImageFolder;
            bool isPdf = !isDirectory && LaunchTargetClassifier.IsSupportedPdfFile(path);

            string title = isDirectory
                ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(title))
            {
                title = path;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var series = new Series(
                Id: Guid.NewGuid(),
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Local,
                ExternalId: $"adhoc:{path}",
                Title: title,
                SortTitle: title,
                Author: null,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            ChapterStorageType storageType = isDirectory
                ? ChapterStorageType.Directory
                : isPdf
                    ? ChapterStorageType.Pdf
                    : ChapterStorageType.Archive;

            long fileSize = 0;
            DateTimeOffset modifiedAt = now;
            if (!isDirectory)
            {
                try
                {
                    var info = new FileInfo(path);
                    fileSize = info.Exists ? info.Length : 0;
                    modifiedAt = info.Exists ? info.LastWriteTimeUtc : now;
                }
                catch (Exception ex)
                {
                    CrashLogger.LogException("MainWindowViewModel.OpenAdHocLocalPathAsync", ex, $"Path={path}");
                }
            }

            var chapter = new Chapter(
                Id: Guid.NewGuid(),
                SeriesId: series.Id,
                SourceType: SourceType.Local,
                ExternalId: $"adhoc:{path}",
                Title: title,
                VolumeName: null,
                VolumeNumber: null,
                ChapterNumber: null,
                SortKey: "0000",
                StorageType: storageType,
                SourcePath: path,
                PageCount: 0,
                FileSizeBytes: fileSize,
                FileModifiedAtUtc: modifiedAt,
                Summary: null,
                Writer: null,
                Penciller: null,
                Tags: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            ActiveReader = new ReaderViewModel(
                series,
                [chapter],
                chapter,
                initialPageIndex: 0,
                existingProgress: null,
                _mangaSource,
                _pageDecoder,
                saveProgressAsync: null,
                _themeService,
                _settingsService,
                ExitReaderAsync,
                requested => FullscreenRequested?.Invoke(this, requested),
                initialItemSettings: null,
                persistenceSourceKind: null,
                persistenceItemKey: null,
                saveItemSettingsAsync: null,
                lastReadSourceType: null,
                lastReadItemKey: null,
                saveLastReadStateAsync: null);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (_settingsService.Current.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenAdHocLocalPathAsync", ex, $"Path={path}");
        }
    }

    private async Task OpenReaderInternalAsync(
        Series series,
        IReadOnlyList<Chapter> orderedChapters,
        Chapter targetChapter,
        int startPageIndex,
        ReadingProgress? existingProgress,
        bool returnToSeriesDetails)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _readerReturnToSeriesDetails = returnToSeriesDetails;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            string seriesKey = series.Id.ToString("D");
            ReaderItemSettings? savedItemSettings = null;
            try
            {
                savedItemSettings = await _readerSettingsRepository
                    .GetReaderItemSettingsAsync(ReaderItemSourceKind.LocalSeries, seriesKey)
                    .ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadLocalReaderSettings", ex, $"SeriesId={series.Id}");
            }

            if (_disposed)
            {
                return;
            }

            ActiveReader = new ReaderViewModel(
                series,
                orderedChapters,
                targetChapter,
                startPageIndex,
                existingProgress,
                _mangaSource,
                _pageDecoder,
                _orchestrator,
                _themeService,
                _settingsService,
                ExitReaderAsync,
                requested => FullscreenRequested?.Invoke(this, requested),
                initialItemSettings: savedItemSettings,
                persistenceSourceKind: ReaderItemSourceKind.LocalSeries,
                persistenceItemKey: seriesKey,
                saveItemSettingsAsync: _readerSettingsRepository.UpsertReaderItemSettingsAsync,
                lastReadSourceType: LastReadSourceType.Library,
                lastReadItemKey: seriesKey,
                saveLastReadStateAsync: _readerSettingsRepository.UpsertLastReadStateAsync);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (_settingsService.Current.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenReaderInternalAsync", ex, $"SeriesId={series.Id}");
        }
    }

    private async Task TryOpenLastReadingOnStartupAsync(AppSettings settings)
    {
        try
        {
            LastReadState? lastRead = await _readerSettingsRepository.GetLastReadStateAsync().ConfigureAwait(false);
            if (_disposed || lastRead is null || string.IsNullOrWhiteSpace(lastRead.ItemKey))
            {
                return;
            }

            if (lastRead.SourceType == LastReadSourceType.Library)
            {
                if (!Guid.TryParse(lastRead.ItemKey, out Guid seriesId))
                {
                    return;
                }

                SeriesDetailsSnapshot? snapshot = await _orchestrator.LoadSeriesDetailsAsync(seriesId).ConfigureAwait(false);
                if (_disposed || snapshot is null || snapshot.Chapters.Count == 0)
                {
                    return;
                }

                List<Chapter> orderedChapters = SeriesDetailsViewModel.SortChaptersNaturally(snapshot.Chapters);
                Chapter? targetChapter = Guid.TryParse(lastRead.ChapterKey, out Guid chapterId)
                    ? orderedChapters.FirstOrDefault(c => c.Id == chapterId)
                    : null;
                targetChapter ??= orderedChapters[0];

                // Verify local source still exists on disk before launching Reader; otherwise fall back silently to Library.
                if (!File.Exists(targetChapter.SourcePath) && !Directory.Exists(targetChapter.SourcePath))
                {
                    return;
                }

                ReadingProgress? existingProgress = snapshot.ProgressByChapter.TryGetValue(targetChapter.Id, out ReadingProgress? prog)
                    ? prog
                    : null;
                int totalPages = Math.Max(targetChapter.PageCount, existingProgress?.TotalPages ?? 0);
                int startPageIndex = totalPages > 0
                    ? Math.Clamp(lastRead.PageIndex, 0, totalPages - 1)
                    : Math.Max(0, lastRead.PageIndex);

                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenReaderInternalAsync(
                            snapshot.Series,
                            orderedChapters,
                            targetChapter,
                            startPageIndex,
                            existingProgress,
                            returnToSeriesDetails: false).ConfigureAwait(true);
                    }
                });

                return;
            }

            if (lastRead.SourceType == LastReadSourceType.Pixiv)
            {
                if (settings.StartInLastReadingLibraryOnly ||
                    string.IsNullOrWhiteSpace(settings.PixivRefreshToken) ||
                    !long.TryParse(lastRead.ItemKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out long artworkId) ||
                    artworkId <= 0)
                {
                    return;
                }

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                PixivArtwork artwork = await _pixivApiClient
                    .GetArtworkDetailAsync(artworkId, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (_disposed || artwork.Pages.Count == 0)
                {
                    return;
                }

                int startPageIndex = Math.Clamp(lastRead.PageIndex, 0, artwork.Pages.Count - 1);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenPixivOnlineReaderInternalAsync(
                            artwork,
                            returnToPixivDetail: false,
                            initialPageIndex: startPageIndex).ConfigureAwait(true);
                    }
                });
                return;
            }

            if (lastRead.SourceType == LastReadSourceType.MangaDex)
            {
                if (settings.StartInLastReadingLibraryOnly ||
                    !settings.ShowMangaDexInSidebar ||
                    string.IsNullOrWhiteSpace(lastRead.ChapterKey))
                {
                    return;
                }

                MangaDexSavedMangaRecord? saved = await _mangaDexStorageRepository
                    .GetSavedMangaByIdAsync(lastRead.ItemKey)
                    .ConfigureAwait(false);

                if (_disposed || saved is null)
                {
                    return;
                }

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: saved.MangaId,
                        languages: settings.MangaDexChapterLanguages,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(false);

                if (_disposed || feed.Items.Count == 0)
                {
                    return;
                }

                IReadOnlyList<MangaDexChapter> readable = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    settings.MangaDexChapterLanguages,
                    ascending: true);

                MangaDexChapter? target = readable.FirstOrDefault(
                    c => string.Equals(c.Id, lastRead.ChapterKey, StringComparison.OrdinalIgnoreCase));

                if (target is null)
                {
                    // Fallback: check raw feed in case the saved chapter wasn't the deduplicated winner.
                    MangaDexChapter? rawTarget = feed.Items.FirstOrDefault(
                        c => !c.IsExternalOnly && string.Equals(c.Id, lastRead.ChapterKey, StringComparison.OrdinalIgnoreCase));
                    if (rawTarget is null)
                    {
                        return;
                    }

                    target = rawTarget;
                    readable = [.. readable.Append(rawTarget).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
                }

                int startPageIndex = target.PageCount > 0
                    ? Math.Clamp(lastRead.PageIndex, 0, target.PageCount - 1)
                    : Math.Max(0, lastRead.PageIndex);

                MangaDexManga manga = saved.ToMangaDexManga();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!_disposed && !IsInReaderMode)
                    {
                        await OpenMangaDexOnlineReaderInternalAsync(
                            manga,
                            readable,
                            target,
                            initialPageIndex: startPageIndex,
                            returnToMangaDexDetail: false).ConfigureAwait(true);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            // Safeguard #4: silently fall back to Library if the last-read item was deleted/moved or Pixiv is offline.
            CrashLogger.LogMessage("INFO", "MainWindowViewModel.TryOpenLastReadingOnStartupAsync", $"Skipped startup resume: {ex.Message}");
        }
    }

    private async Task ExitReaderAsync()
    {
        if (IsFullscreen)
        {
            FullscreenRequested?.Invoke(this, false);
        }

        await CloseActiveReaderAsync().ConfigureAwait(true);
        IsInReaderMode = false;

        if (_readerReturnToMangaDexDetail && _activeMangaDexDetail is not null)
        {
            CurrentContent = _activeMangaDexDetail;
            _ = _activeMangaDexDetail.RefreshProgressAndSaveStateAsync();
            return;
        }

        if (_readerReturnToPixivDetail && _activePixivDetail is not null)
        {
            if (_activePixivDetail is PixivArtworkDetailViewModel detail && !string.IsNullOrWhiteSpace(detail.DominantColorHex))
            {
                _themeService.SetDynamicOverride(detail.DominantColorHex);
            }
            else
            {
                _themeService.SetDynamicOverride(null);
            }

            CurrentContent = _activePixivDetail;
            return;
        }

        if (_readerReturnToSeriesDetails && _activeSeriesDetails is not null)
        {
            _themeService.SetDynamicOverride(_activeSeriesDetails.Series.DominantColorHex);
            CurrentContent = _activeSeriesDetails;
            _ = _activeSeriesDetails.RefreshAsync();
            return;
        }

        _themeService.SetDynamicOverride(null);
        CurrentContent = _sections[SelectedSection];
    }

    private async Task ExitReaderToSectionAsync(NavSection section)
    {
        try
        {
            if (IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, false);
            }

            await CloseActiveReaderAsync().ConfigureAwait(true);
            IsInReaderMode = false;
            DisposeActiveSeriesDetails();
            ClearPixivDetailStack();
            _themeService.SetDynamicOverride(null);

            SelectedSection = section;
            UpdateNavSelection(section);
            CurrentContent = _sections[section];
            if (section == NavSection.Pixiv)
            {
                PixivSection.EnsureActiveTabLoaded();
            }
            else if (section == NavSection.Settings)
            {
                SettingsSection.OnActivated();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.ExitReaderToSectionAsync", ex);
        }
    }

    private void OpenPixivOnlineReader(PixivArtwork artwork)
    {
        _ = OpenPixivOnlineReaderInternalAsync(artwork, returnToPixivDetail: true);
    }

    private void QuickReadPixivArtwork(PixivArtwork? artwork, long artworkId)
    {
        if (artwork is not null && artwork.Pages.Count > 0)
        {
            _ = OpenPixivOnlineReaderInternalAsync(artwork, returnToPixivDetail: IsViewingPixivDetail);
            return;
        }

        _ = QuickReadPixivArtworkByIdAsync(artworkId);
    }

    private async Task QuickReadPixivArtworkByIdAsync(long artworkId)
    {
        if (_disposed)
        {
            return;
        }

        if (!_pixivAuthService.HasRefreshToken)
        {
            OpenPixivArtworkDetail(null, artworkId);
            return;
        }

        try
        {
            PixivArtwork fetched = await _pixivApiClient.GetArtworkDetailAsync(artworkId).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            await OpenPixivOnlineReaderInternalAsync(fetched, returnToPixivDetail: IsViewingPixivDetail).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.QuickReadPixivArtworkByIdAsync", ex, $"ArtworkId={artworkId}");
            if (!_disposed)
            {
                OpenPixivArtworkDetail(null, artworkId);
            }
        }
    }

    private async Task OpenPixivOnlineReaderInternalAsync(
        PixivArtwork artwork,
        bool returnToPixivDetail,
        int initialPageIndex = 0)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            AppSettings settings = _settingsService.Current;
            var onlineSource = new PixivOnlineMangaSource(artwork, settings.PixivReadingQuality, _pixivImageClient);

            Guid ephemeralSeriesId = Guid.NewGuid();
            Guid ephemeralChapterId = Guid.NewGuid();
            int pageCount = Math.Max(1, artwork.Pages.Count);
            int clampedStartPage = Math.Clamp(initialPageIndex, 0, Math.Max(0, pageCount - 1));
            string artworkKey = artwork.Id.ToString(CultureInfo.InvariantCulture);

            // Only Saved Pixiv artworks persist per-item Reader settings; unsaved artworks use Global Settings only.
            bool isSavedArtwork = false;
            ReaderItemSettings? savedItemSettings = null;
            try
            {
                isSavedArtwork = await _pixivStorage.IsArtworkSavedAsync(artwork.Id).ConfigureAwait(true);
                if (isSavedArtwork)
                {
                    savedItemSettings = await _readerSettingsRepository
                        .GetReaderItemSettingsAsync(ReaderItemSourceKind.PixivSavedArtwork, artworkKey)
                        .ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadPixivReaderSettings", ex, $"ArtworkId={artwork.Id}");
            }

            if (_disposed)
            {
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var ephemeralSeries = new Series(
                Id: ephemeralSeriesId,
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Online,
                ExternalId: $"pixiv:{artwork.Id}",
                Title: artwork.Title,
                SortTitle: artwork.Title,
                Author: artwork.Artist.Name,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: artwork.CreatedAtUtc,
                UpdatedAtUtc: now);

            var ephemeralChapter = new Chapter(
                Id: ephemeralChapterId,
                SeriesId: ephemeralSeriesId,
                SourceType: SourceType.Online,
                ExternalId: $"pixiv:{artwork.Id}:p",
                Title: artwork.Artist.Name,
                VolumeName: null,
                VolumeNumber: null,
                ChapterNumber: null,
                SortKey: "0001",
                StorageType: ChapterStorageType.Directory,
                SourcePath: $"https://www.pixiv.net/artworks/{artwork.Id}",
                PageCount: pageCount,
                FileSizeBytes: 0,
                FileModifiedAtUtc: artwork.CreatedAtUtc,
                Summary: null,
                Writer: artwork.Artist.Name,
                Penciller: null,
                Tags: null,
                CreatedAtUtc: artwork.CreatedAtUtc,
                UpdatedAtUtc: now);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = returnToPixivDetail;
            _readerReturnToMangaDexDetail = false;
            _themeService.SetDynamicOverride(null);

            ActiveReader = new ReaderViewModel(
                series: ephemeralSeries,
                chapters: [ephemeralChapter],
                initialChapter: ephemeralChapter,
                initialPageIndex: clampedStartPage,
                existingProgress: null,
                mangaSource: onlineSource,
                pageDecoder: _pageDecoder,
                saveProgressAsync: null,
                themeService: _themeService,
                settingsService: _settingsService,
                onExitRequested: ExitReaderAsync,
                onFullscreenRequested: requested => FullscreenRequested?.Invoke(this, requested),
                forwardPreloadNextPages: settings.PixivPreloadNextPages,
                initialItemSettings: isSavedArtwork ? savedItemSettings : null,
                persistenceSourceKind: isSavedArtwork ? ReaderItemSourceKind.PixivSavedArtwork : null,
                persistenceItemKey: isSavedArtwork ? artworkKey : null,
                saveItemSettingsAsync: isSavedArtwork ? _readerSettingsRepository.UpsertReaderItemSettingsAsync : null,
                lastReadSourceType: LastReadSourceType.Pixiv,
                lastReadItemKey: artworkKey,
                saveLastReadStateAsync: _readerSettingsRepository.UpsertLastReadStateAsync);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (settings.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenPixivOnlineReaderInternalAsync", ex, $"ArtworkId={artwork.Id}");
        }
    }

    private static async Task DisposeReaderSafelyAsync(ReaderViewModel reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.DisposeReaderSafelyAsync", ex);
        }
    }

    private async Task OpenMangaDexOnlineReaderInternalAsync(
        MangaDexManga manga,
        IReadOnlyList<MangaDexChapter> ascendingReadableChapters,
        MangaDexChapter targetChapter,
        int initialPageIndex = 0,
        bool returnToMangaDexDetail = true)
    {
        try
        {
            await CloseActiveReaderAsync().ConfigureAwait(true);
            if (_disposed || ascendingReadableChapters.Count == 0)
            {
                return;
            }

            AppSettings settings = _settingsService.Current;
            var onlineSource = new MangaDexOnlineMangaSource(
                _mangaDexApiClient,
                _mangaDexImageClient,
                () => _settingsService.Current.MangaDexReadingQuality);

            Guid ephemeralSeriesId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            var ephemeralSeries = new Series(
                Id: ephemeralSeriesId,
                LibraryRootId: Guid.Empty,
                SourceType: SourceType.Online,
                ExternalId: $"mangadex:{manga.Id}",
                Title: manga.Title,
                SortTitle: manga.Title,
                Author: manga.PrimaryCreator,
                Tags: null,
                CoverPath: null,
                DominantColorHex: null,
                IsFavorite: false,
                PreferredReadingMode: null,
                PreferredReadingDirection: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            var readerChapters = new List<Chapter>(ascendingReadableChapters.Count);
            var chapterGuidToMdId = new Dictionary<Guid, string>(ascendingReadableChapters.Count);
            Chapter? initialChapter = null;

            for (int i = 0; i < ascendingReadableChapters.Count; i++)
            {
                MangaDexChapter mdCh = ascendingReadableChapters[i];
                Guid chapterGuid = Guid.NewGuid();
                var chapter = new Chapter(
                    Id: chapterGuid,
                    SeriesId: ephemeralSeriesId,
                    SourceType: SourceType.Online,
                    ExternalId: mdCh.Id,
                    Title: mdCh.DisplayTitle,
                    VolumeName: mdCh.Volume,
                    VolumeNumber: null,
                    ChapterNumber: mdCh.SortOrderNumber,
                    SortKey: (i + 1).ToString("D5", CultureInfo.InvariantCulture),
                    StorageType: ChapterStorageType.Directory,
                    SourcePath: $"https://mangadex.org/chapter/{mdCh.Id}",
                    PageCount: Math.Max(1, mdCh.PageCount),
                    FileSizeBytes: 0,
                    FileModifiedAtUtc: mdCh.PublishAtUtc,
                    Summary: null,
                    Writer: manga.Author,
                    Penciller: manga.Artist,
                    Tags: null,
                    CreatedAtUtc: mdCh.PublishAtUtc,
                    UpdatedAtUtc: now);

                readerChapters.Add(chapter);
                chapterGuidToMdId[chapterGuid] = mdCh.Id;
                if (string.Equals(mdCh.Id, targetChapter.Id, StringComparison.OrdinalIgnoreCase))
                {
                    initialChapter = chapter;
                }
            }

            initialChapter ??= readerChapters[0];

            // Load Saved state, per-item Reader settings (Saved only), and existing chapter progress.
            bool isSaved = false;
            ReaderItemSettings? savedItemSettings = null;
            MangaDexReadingProgress? existingMdProgress = null;

            try
            {
                isSaved = await _mangaDexStorageRepository.IsMangaSavedAsync(manga.Id).ConfigureAwait(true);
                if (isSaved)
                {
                    savedItemSettings = await _readerSettingsRepository
                        .GetReaderItemSettingsAsync(ReaderItemSourceKind.MangaDexSavedManga, manga.Id)
                        .ConfigureAwait(true);
                }

                existingMdProgress = await _mangaDexStorageRepository
                    .GetChapterProgressAsync(manga.Id, initialChapter.ExternalId)
                    .ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("MainWindowViewModel.LoadMangaDexReaderState", ex, $"MangaId={manga.Id}");
            }

            if (_disposed)
            {
                return;
            }

            ReadingProgress? existingProgress = existingMdProgress is null
                ? null
                : new ReadingProgress(
                    ChapterId: initialChapter.Id,
                    SeriesId: ephemeralSeriesId,
                    CurrentPageIndex: existingMdProgress.LastPageIndex,
                    TotalPages: existingMdProgress.TotalPages,
                    IsCompleted: existingMdProgress.IsCompleted,
                    ReadingMode: savedItemSettings?.ReadingMode ?? settings.DefaultReadingMode,
                    ReadingDirection: savedItemSettings?.ReadingDirection ?? settings.DefaultReadingDirection,
                    LastReadAtUtc: existingMdProgress.UpdatedAtUtc);

            int clampedStartPage = initialChapter.PageCount > 0
                ? Math.Clamp(initialPageIndex, 0, initialChapter.PageCount - 1)
                : Math.Max(0, initialPageIndex);

            _readerReturnToSeriesDetails = false;
            _readerReturnToPixivDetail = false;
            _readerReturnToMangaDexDetail = returnToMangaDexDetail;
            _themeService.SetDynamicOverride(null);

            // Progress persists for all read MangaDex chapters; per-item ReaderItemSettings and
            // LastReadState persist strictly for Saved MangaDex titles.
            ActiveReader = new ReaderViewModel(
                series: ephemeralSeries,
                chapters: readerChapters,
                initialChapter: initialChapter,
                initialPageIndex: clampedStartPage,
                existingProgress: existingProgress,
                mangaSource: onlineSource,
                pageDecoder: _pageDecoder,
                saveProgressAsync: async (progress, ct) =>
                {
                    if (!chapterGuidToMdId.TryGetValue(progress.ChapterId, out string? mdChapterId))
                    {
                        return;
                    }

                    await _mangaDexStorageRepository.UpsertReadingProgressAsync(
                        new MangaDexReadingProgress(
                            MangaId: manga.Id,
                            ChapterId: mdChapterId,
                            LastPageIndex: Math.Max(0, progress.CurrentPageIndex),
                            TotalPages: Math.Max(0, progress.TotalPages),
                            IsCompleted: progress.IsCompleted,
                            UpdatedAtUtc: progress.LastReadAtUtc),
                        ct).ConfigureAwait(false);

                    if (isSaved && progress.IsCompleted)
                    {
                        IReadOnlyDictionary<string, MangaDexReadingProgress> allProgress =
                            await _mangaDexStorageRepository.GetReadingProgressForMangaAsync(manga.Id, ct).ConfigureAwait(false);
                        int unread = MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                            ascendingReadableChapters,
                            allProgress,
                            _settingsService.Current.MangaDexChapterLanguages);
                        await _mangaDexStorageRepository.UpdateSavedMangaUnreadCountAsync(manga.Id, unread, ct).ConfigureAwait(false);
                    }

                    _mangaDexSyncBus.NotifyReadingProgressChanged(manga.Id);
                },
                themeService: _themeService,
                settingsService: _settingsService,
                onExitRequested: ExitReaderAsync,
                onFullscreenRequested: requested => FullscreenRequested?.Invoke(this, requested),
                forwardPreloadNextPages: settings.MangaDexPreloadNextPages,
                initialItemSettings: savedItemSettings,
                persistenceSourceKind: isSaved ? ReaderItemSourceKind.MangaDexSavedManga : null,
                persistenceItemKey: isSaved ? manga.Id : null,
                saveItemSettingsAsync: isSaved ? _readerSettingsRepository.UpsertReaderItemSettingsAsync : null,
                lastReadSourceType: isSaved ? LastReadSourceType.MangaDex : null,
                lastReadItemKey: isSaved ? manga.Id : null,
                saveLastReadStateAsync: isSaved ? _readerSettingsRepository.UpsertLastReadStateAsync : null);

            ActiveReader.SyncFullscreenState(IsFullscreen);
            IsInReaderMode = true;

            if (settings.StartReadingInFullscreen && !IsFullscreen)
            {
                FullscreenRequested?.Invoke(this, true);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexOnlineReaderInternalAsync", ex, $"MangaId={manga.Id}");
        }
    }
}
