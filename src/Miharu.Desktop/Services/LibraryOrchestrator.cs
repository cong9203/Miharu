using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.Services;

/// <summary>
/// Immutable snapshot of library roots, series, progress summaries, and continue-reading entries
/// loaded off the UI thread.
/// </summary>
public sealed record LibrarySnapshot(
    IReadOnlyList<LibraryRoot> Roots,
    IReadOnlyList<Series> Series,
    IReadOnlyDictionary<Guid, SeriesProgressSummary> ProgressBySeries,
    IReadOnlyList<ContinueReadingItem> ContinueReading,
    IReadOnlyList<Shelf> Shelves,
    IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> SeriesIdsByShelf);

/// <summary>
/// Immutable snapshot of a single series, its chapters, and per-chapter reading progress
/// loaded off the UI thread.
/// </summary>
public sealed record SeriesDetailsSnapshot(
    Series Series,
    IReadOnlyList<Chapter> Chapters,
    IReadOnlyDictionary<Guid, ReadingProgress> ProgressByChapter);

/// <summary>
/// Event payload describing background scan and cover synchronization status.
/// </summary>
public sealed class LibraryScanStateChangedEventArgs : EventArgs
{
    public LibraryScanStateChangedEventArgs(bool isScanning, string statusText, IReadOnlyList<string> warnings)
    {
        IsScanning = isScanning;
        StatusText = statusText;
        Warnings = warnings;
    }

    public bool IsScanning { get; }
    public string StatusText { get; }
    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>
/// Event payload emitted when a series favorite flag is persisted.
/// </summary>
public sealed class SeriesFavoriteChangedEventArgs : EventArgs
{
    public SeriesFavoriteChangedEventArgs(Guid seriesId, bool isFavorite)
    {
        SeriesId = seriesId;
        IsFavorite = isFavorite;
    }

    public Guid SeriesId { get; }
    public bool IsFavorite { get; }
}

/// <summary>
/// Event payload emitted when a series is added to or removed from a custom shelf.
/// </summary>
public sealed class SeriesShelfMembershipChangedEventArgs : EventArgs
{
    public SeriesShelfMembershipChangedEventArgs(Guid shelfId, Guid seriesId, bool isMember)
    {
        ShelfId = shelfId;
        SeriesId = seriesId;
        IsMember = isMember;
    }

    public Guid ShelfId { get; }
    public Guid SeriesId { get; }
    public bool IsMember { get; }
}

/// <summary>
/// Coordinates off-thread SQLite library queries, deduplicated background scanning,
/// WebP cover synchronization, and change notifications for Desktop ViewModels.
/// </summary>
public sealed class LibraryOrchestrator : IDisposable
{
    private readonly ILibraryRepository _repository;
    private readonly ILibraryScanner _scanner;
    private readonly CoverSyncService _coverSyncService;
    private readonly SqliteDatabaseBackupService _backupService;
    private readonly IComicInfoWriter? _comicInfoWriter;
    private readonly ILibraryFolderWatcher? _folderWatcher;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly CancellationTokenSource _shutdownCts = new();
    private int _scanGateRefCount = 1;
    private int _fullRescanQueuedOrRunning;
    private int _pendingFullRescanAfterCurrent;
    private int _disposed;

    public LibraryOrchestrator(
        ILibraryRepository repository,
        ILibraryScanner scanner,
        CoverSyncService coverSyncService,
        SqliteDatabaseBackupService backupService,
        IComicInfoWriter? comicInfoWriter = null,
        ILibraryFolderWatcher? folderWatcher = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(coverSyncService);
        ArgumentNullException.ThrowIfNull(backupService);

        _repository = repository;
        _scanner = scanner;
        _coverSyncService = coverSyncService;
        _backupService = backupService;
        _comicInfoWriter = comicInfoWriter;
        _folderWatcher = folderWatcher;
    }

    public bool IsScanning { get; private set; }

    public string ScanStatusText { get; private set; } = string.Empty;

    public IReadOnlyList<string> LastWarnings { get; private set; } = [];

    public event EventHandler<LibraryScanStateChangedEventArgs>? ScanStateChanged;

    public event EventHandler? LibraryDataChanged;

    public event EventHandler<SeriesFavoriteChangedEventArgs>? SeriesFavoriteChanged;

    public event EventHandler<SeriesShelfMembershipChangedEventArgs>? SeriesShelfMembershipChanged;

    /// <summary>
    /// Loads all library roots, series, aggregate chapter progress, and continue-reading entries off the UI thread.
    /// </summary>
    public Task<LibrarySnapshot> LoadSnapshotAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<LibraryRoot> roots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
            _folderWatcher?.UpdateRoots(roots);
            IReadOnlyList<Series> series = await _repository.GetAllSeriesAsync(ct).ConfigureAwait(false);
            IReadOnlyList<SeriesProgressSummary> summaries = await _repository.GetSeriesProgressSummariesAsync(ct).ConfigureAwait(false);
            IReadOnlyList<ContinueReadingItem> continueReading = await _repository.GetContinueReadingAsync(limit: 24, ct).ConfigureAwait(false);
            IReadOnlyList<Shelf> shelves = await _repository.GetShelvesAsync(ct).ConfigureAwait(false);
            IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> seriesIdsByShelf = await _repository.GetAllShelfSeriesMapAsync(ct).ConfigureAwait(false);

            Dictionary<Guid, SeriesProgressSummary> progressMap = summaries.ToDictionary(static s => s.SeriesId);
            return new LibrarySnapshot(roots, series, progressMap, continueReading, shelves, seriesIdsByShelf);
        }, cancellationToken);

    /// <summary>
    /// Adds (or reuses) a local manga root directory and scans it + generates covers in the background.
    /// </summary>
    public Task<LibraryRoot?> AddRootAndScanAsync(string folderPath, CancellationToken cancellationToken = default) =>
        Task.Run<LibraryRoot?>(async () =>
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return null;
            }

            string normalizedPath = Path.GetFullPath(folderPath.Trim());
            if (!Directory.Exists(normalizedPath))
            {
                return null;
            }

            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<LibraryRoot> existingRoots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
            LibraryRoot? existing = existingRoots.FirstOrDefault(
                r => string.Equals(
                    Path.GetFullPath(r.Path),
                    normalizedPath,
                    StringComparison.OrdinalIgnoreCase));

            LibraryRoot root;
            if (existing is not null)
            {
                root = existing;
            }
            else
            {
                string trimmed = normalizedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string displayName = Path.GetFileName(trimmed);
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    displayName = normalizedPath;
                }

                root = await _repository.UpsertLibraryRootAsync(
                    new LibraryRoot(
                        Guid.NewGuid(),
                        displayName,
                        normalizedPath,
                        SourceType.Local,
                        DateTimeOffset.UtcNow),
                    ct).ConfigureAwait(false);

                IReadOnlyList<LibraryRoot> updatedRoots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
                _folderWatcher?.UpdateRoots(updatedRoots);
                RaiseLibraryDataChanged();
            }

            await ScanRootsInternalAsync([root], ct).ConfigureAwait(false);
            return root;
        }, cancellationToken);

    /// <summary>
    /// Removes a configured library root (cascading its series, chapters, and progress) off the UI thread.
    /// </summary>
    public Task RemoveRootAsync(Guid rootId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await _repository.DeleteLibraryRootAsync(rootId, ct).ConfigureAwait(false);
            IReadOnlyList<LibraryRoot> updatedRoots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
            _folderWatcher?.UpdateRoots(updatedRoots);
            RaiseLibraryDataChanged();
        }, cancellationToken);

    /// <summary>
    /// Scans all configured library roots and synchronizes covers off the UI thread.
    /// Concurrent full-rescan calls are coalesced so changes arriving mid-scan are never dropped.
    /// </summary>
    public Task RescanAllAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return Task.CompletedTask;
        }

        if (Interlocked.CompareExchange(ref _fullRescanQueuedOrRunning, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _pendingFullRescanAfterCurrent, 1);
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                using ShutdownTokenLease linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
                CancellationToken ct = linkedCts.Token;

                do
                {
                    Interlocked.Exchange(ref _pendingFullRescanAfterCurrent, 0);
                    IReadOnlyList<LibraryRoot> roots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
                    if (roots.Count == 0)
                    {
                        UpdateScanState(false, string.Empty, []);
                        return;
                    }

                    await ScanRootsInternalAsync(roots, ct).ConfigureAwait(false);
                }
                while (Interlocked.Exchange(ref _pendingFullRescanAfterCurrent, 0) != 0 && !ct.IsCancellationRequested);
            }
            catch (OperationCanceledException)
            {
                // Shutdown or caller cancellation.
            }
            finally
            {
                Interlocked.Exchange(ref _fullRescanQueuedOrRunning, 0);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Scans a specific subset of library roots (e.g., triggered by <see cref="ILibraryFolderWatcher"/>),
    /// coalescing cleanly with any already-running scan.
    /// </summary>
    public Task RescanRootsAsync(IReadOnlyList<Guid> rootIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rootIds);
        if (rootIds.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (Volatile.Read(ref _fullRescanQueuedOrRunning) != 0)
        {
            Interlocked.Exchange(ref _pendingFullRescanAfterCurrent, 1);
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
                CancellationToken ct = linkedCts.Token;

                IReadOnlyList<LibraryRoot> allRoots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
                HashSet<Guid> targetSet = [.. rootIds];
                List<LibraryRoot> roots = allRoots.Where(r => targetSet.Contains(r.Id)).ToList();
                if (roots.Count == 0)
                {
                    return;
                }

                await ScanRootsInternalAsync(roots, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown.
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Persists a series favorite toggle off the UI thread and broadcasts the change.
    /// </summary>
    public Task SetFavoriteAsync(Guid seriesId, bool isFavorite, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await _repository.SetSeriesFavoriteAsync(seriesId, isFavorite, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            SeriesFavoriteChanged?.Invoke(this, new SeriesFavoriteChangedEventArgs(seriesId, isFavorite));
        }, cancellationToken);

    /// <summary>
    /// Returns all custom shelves ordered by <see cref="Shelf.SortOrder"/> off the UI thread.
    /// </summary>
    public Task<IReadOnlyList<Shelf>> GetShelvesAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            return await _repository.GetShelvesAsync(linkedCts.Token).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>
    /// Creates a new custom shelf off the UI thread (enforcing the max-4 limit) and refreshes views.
    /// </summary>
    public Task<Shelf> CreateShelfAsync(string name, string? iconKey = null, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            Shelf created = await _repository.CreateShelfAsync(name, iconKey, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
            return created;
        }, cancellationToken);

    /// <summary>
    /// Renames and/or updates the icon of an existing custom shelf off the UI thread and refreshes views.
    /// </summary>
    public Task<Shelf?> RenameShelfAsync(Guid shelfId, string newName, string? iconKey = null, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            Shelf? renamed = await _repository.RenameShelfAsync(shelfId, newName, iconKey, linkedCts.Token).ConfigureAwait(false);
            if (renamed is not null)
            {
                RaiseLibraryDataChanged();
            }

            return renamed;
        }, cancellationToken);

    /// <summary>
    /// Persists a new display order for custom shelves off the UI thread and refreshes views.
    /// </summary>
    public Task ReorderShelvesAsync(IReadOnlyList<Guid> orderedShelfIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedShelfIds);

        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.ReorderShelvesAsync(orderedShelfIds, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Deletes a custom shelf and its virtual membership links only (never deleting series or disk files).
    /// </summary>
    public Task DeleteShelfAsync(Guid shelfId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.DeleteShelfAsync(shelfId, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);

    /// <summary>
    /// Adds a series to a custom shelf off the UI thread and broadcasts membership updates incrementally.
    /// </summary>
    public Task AddSeriesToShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.AddSeriesToShelfAsync(shelfId, seriesId, linkedCts.Token).ConfigureAwait(false);
            SeriesShelfMembershipChanged?.Invoke(this, new SeriesShelfMembershipChangedEventArgs(shelfId, seriesId, true));
        }, cancellationToken);

    /// <summary>
    /// Removes a series from a custom shelf off the UI thread and broadcasts membership updates incrementally.
    /// </summary>
    public Task RemoveSeriesFromShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.RemoveSeriesFromShelfAsync(shelfId, seriesId, linkedCts.Token).ConfigureAwait(false);
            SeriesShelfMembershipChanged?.Invoke(this, new SeriesShelfMembershipChangedEventArgs(shelfId, seriesId, false));
        }, cancellationToken);

    /// <summary>
    /// Toggles membership of a series in a custom shelf off the UI thread and returns the resulting state.
    /// </summary>
    public Task<bool> ToggleSeriesInShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<Guid> currentShelfIds = await _repository.GetShelfIdsForSeriesAsync(seriesId, ct).ConfigureAwait(false);
            bool isCurrentlyInShelf = currentShelfIds.Contains(shelfId);
            if (isCurrentlyInShelf)
            {
                await _repository.RemoveSeriesFromShelfAsync(shelfId, seriesId, ct).ConfigureAwait(false);
            }
            else
            {
                await _repository.AddSeriesToShelfAsync(shelfId, seriesId, ct).ConfigureAwait(false);
            }

            bool isNowMember = !isCurrentlyInShelf;
            SeriesShelfMembershipChanged?.Invoke(this, new SeriesShelfMembershipChangedEventArgs(shelfId, seriesId, isNowMember));
            return isNowMember;
        }, cancellationToken);

    /// <summary>
    /// Returns the ordered list of custom shelf IDs currently containing the specified series.
    /// </summary>
    public Task<IReadOnlyList<Guid>> GetShelfIdsForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            return await _repository.GetShelfIdsForSeriesAsync(seriesId, linkedCts.Token).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>
    /// Sets favorite status for multiple series in one atomic SQLite transaction.
    /// </summary>
    public Task SetSeriesFavoriteBatchAsync(IReadOnlyList<Guid> seriesIds, bool isFavorite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.SetSeriesFavoriteBatchAsync(seriesIds, isFavorite, DateTimeOffset.UtcNow, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Adds or removes multiple series from a custom shelf in one atomic SQLite transaction.
    /// </summary>
    public Task SetSeriesShelfMembershipBatchAsync(Guid shelfId, IReadOnlyList<Guid> seriesIds, bool isMember, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.SetSeriesShelfMembershipBatchAsync(shelfId, seriesIds, isMember, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Marks all chapters of multiple series as read or unread in one atomic SQLite transaction.
    /// </summary>
    public Task SetSeriesCompletedBatchAsync(IReadOnlyList<Guid> seriesIds, bool isCompleted, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            await _repository.SetSeriesCompletedBatchAsync(seriesIds, isCompleted, DateTimeOffset.UtcNow, linkedCts.Token).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Applies an explicit opt-in batch metadata update across multiple series in one atomic SQLite transaction.
    /// </summary>
    public Task<IReadOnlyList<Series>> UpdateSeriesMetadataBatchAsync(
        IReadOnlyList<Guid> seriesIds,
        BatchSeriesMetadataUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        ArgumentNullException.ThrowIfNull(update);
        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            IReadOnlyList<Series> updated = await _repository
                .UpdateSeriesMetadataBatchAsync(seriesIds, update, DateTimeOffset.UtcNow, linkedCts.Token)
                .ConfigureAwait(false);
            if (updated.Count > 0)
            {
                RaiseLibraryDataChanged();
            }

            return updated;
        }, cancellationToken);
    }

    /// <summary>
    /// Writes editable series metadata back to <c>ComicInfo.xml</c> off the UI thread while suppressing
    /// <see cref="ILibraryFolderWatcher"/> events for each written path so no rescan loop occurs.
    /// </summary>
    public Task<ComicInfoBatchWriteResult> WriteSeriesComicInfoAsync(
        IReadOnlyList<Guid> seriesIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        return Task.Run(async () =>
        {
            if (_comicInfoWriter is null)
            {
                return new ComicInfoBatchWriteResult([]);
            }

            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<LibraryRoot> roots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
            Dictionary<Guid, LibraryRoot> rootsById = roots.ToDictionary(static r => r.Id);

            var targets = new List<ComicInfoWriteTarget>(seriesIds.Count);
            var suppressionScopes = new List<IDisposable>(seriesIds.Count);
            try
            {
                foreach (Guid seriesId in seriesIds.Distinct())
                {
                    Series? series = await _repository.GetSeriesByIdAsync(seriesId, ct).ConfigureAwait(false);
                    if (series is null || !rootsById.TryGetValue(series.LibraryRootId, out LibraryRoot? root))
                    {
                        continue;
                    }

                    string relative = series.ExternalId.Replace('/', Path.DirectorySeparatorChar);
                    string targetPath = Path.Combine(root.Path, relative);
                    IReadOnlyList<Chapter> chapters = await _repository.GetChaptersBySeriesAsync(seriesId, ct).ConfigureAwait(false);

                    if (_folderWatcher is not null)
                    {
                        suppressionScopes.Add(_folderWatcher.SuppressPath(targetPath, TimeSpan.FromMilliseconds(2500)));
                        foreach (Chapter ch in chapters)
                        {
                            if (!string.IsNullOrWhiteSpace(ch.SourcePath))
                            {
                                suppressionScopes.Add(_folderWatcher.SuppressPath(ch.SourcePath, TimeSpan.FromMilliseconds(2500)));
                            }
                        }
                    }

                    targets.Add(new ComicInfoWriteTarget(series, targetPath, chapters, root.Path));
                }

                return await _comicInfoWriter.WriteSeriesMetadataAsync(targets, ct).ConfigureAwait(false);
            }
            finally
            {
                for (int i = suppressionScopes.Count - 1; i >= 0; i--)
                {
                    suppressionScopes[i].Dispose();
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Persists edited series metadata off the UI thread and broadcasts a library data change
    /// so Series Details, Library cards, Favorites, and Search refresh immediately.
    /// </summary>
    public Task<Series?> UpdateSeriesMetadataAsync(
        Guid seriesId,
        SeriesMetadataUpdate metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        return Task.Run<Series?>(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            Series? updated = await _repository
                .UpdateSeriesMetadataAsync(seriesId, metadata, DateTimeOffset.UtcNow, ct)
                .ConfigureAwait(false);

            if (updated is not null)
            {
                RaiseLibraryDataChanged();
            }

            return updated;
        }, cancellationToken);
    }

    /// <summary>
    /// Reads <c>ComicInfo.xml</c> for a series from its folder or first archive off the UI thread.
    /// </summary>
    public Task<ComicInfoMetadata?> ReadSeriesComicInfoAsync(
        Guid seriesId,
        CancellationToken cancellationToken = default) =>
        Task.Run<ComicInfoMetadata?>(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            Series? series = await _repository.GetSeriesByIdAsync(seriesId, ct).ConfigureAwait(false);
            if (series is null)
            {
                return null;
            }

            LibraryRoot? root = await _repository.GetLibraryRootByIdAsync(series.LibraryRootId, ct).ConfigureAwait(false);
            if (root is null)
            {
                return null;
            }

            string relative = series.ExternalId.Replace('/', Path.DirectorySeparatorChar);
            string seriesDirPath = Path.Combine(root.Path, relative);
            return _scanner.ReadSeriesComicInfo(seriesDirPath);
        }, cancellationToken);

    /// <summary>
    /// Loads a single series along with all of its chapters and reading progress entries off the UI thread.
    /// </summary>
    public Task<SeriesDetailsSnapshot?> LoadSeriesDetailsAsync(Guid seriesId, CancellationToken cancellationToken = default) =>
        Task.Run<SeriesDetailsSnapshot?>(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            Series? series = await _repository.GetSeriesByIdAsync(seriesId, ct).ConfigureAwait(false);
            if (series is null)
            {
                return null;
            }

            IReadOnlyList<Chapter> chapters = await _repository.GetChaptersBySeriesAsync(seriesId, ct).ConfigureAwait(false);
            IReadOnlyList<ReadingProgress> progressList = await _repository.GetReadingProgressBySeriesAsync(seriesId, ct).ConfigureAwait(false);
            Dictionary<Guid, ReadingProgress> progressMap = progressList.ToDictionary(static p => p.ChapterId);

            return new SeriesDetailsSnapshot(series, chapters, progressMap);
        }, cancellationToken);

    /// <summary>
    /// Aggregates distinct previously used Tags, Release Years, Authors, Characters, and Series names
    /// across the local library off the UI thread for quick-select chips in Edit Metadata.
    /// </summary>
    public Task<SavedMetadataSuggestions> LoadSavedMetadataSuggestionsAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<Series> allSeries = await _repository.GetAllSeriesAsync(ct).ConfigureAwait(false);
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var years = new HashSet<int>();
            var authors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var characters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seriesNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Series series in allSeries)
            {
                AddTokens(series.Tags, tags);
                AddTokens(series.Characters, characters);
                AddSingleOrDelimited(series.Author, authors);
                if (!string.IsNullOrWhiteSpace(series.SeriesName))
                {
                    seriesNames.Add(series.SeriesName.Trim());
                }

                if (series.Year.HasValue)
                {
                    years.Add(series.Year.Value);
                }
            }

            return new SavedMetadataSuggestions(
                Tags: tags.OrderBy(static t => t, NaturalStringComparer.OrdinalIgnoreCase).ToArray(),
                Years: years.OrderByDescending(static y => y).ToArray(),
                Authors: authors.OrderBy(static a => a, NaturalStringComparer.OrdinalIgnoreCase).ToArray(),
                Characters: characters.OrderBy(static c => c, NaturalStringComparer.OrdinalIgnoreCase).ToArray(),
                SeriesNames: seriesNames.OrderBy(static s => s, NaturalStringComparer.OrdinalIgnoreCase).ToArray());
        }, cancellationToken);

    private static void AddTokens(string? raw, HashSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (string token in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            target.Add(token);
        }
    }

    private static void AddSingleOrDelimited(string? raw, HashSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (string token in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            target.Add(token);
        }
    }

    /// <summary>
    /// Persists reading progress off the UI thread and broadcasts a library data change
    /// so Library, Continue Reading, and Series Details stay synchronized.
    /// </summary>
    public Task SaveReadingProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await _repository.UpsertReadingProgressAsync(progress, ct).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Marks a chapter as read (completed) or unread (clearing its progress row) off the UI thread.
    /// </summary>
    public Task SetChapterCompletedAsync(
        Series series,
        Chapter chapter,
        bool isCompleted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(chapter);

        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            if (isCompleted)
            {
                ReadingProgress? existing = await _repository.GetReadingProgressAsync(chapter.Id, ct).ConfigureAwait(false);
                int totalPages = Math.Max(chapter.PageCount, existing?.TotalPages ?? 0);
                int lastPageIndex = totalPages > 0 ? totalPages - 1 : 0;
                ReadingMode mode = existing?.ReadingMode ?? series.PreferredReadingMode ?? ReadingMode.SinglePage;
                ReadingDirection direction = existing?.ReadingDirection ?? series.PreferredReadingDirection ?? ReadingDirection.RightToLeft;

                var completed = new ReadingProgress(
                    ChapterId: chapter.Id,
                    SeriesId: series.Id,
                    CurrentPageIndex: lastPageIndex,
                    TotalPages: totalPages,
                    IsCompleted: true,
                    ReadingMode: mode,
                    ReadingDirection: direction,
                    LastReadAtUtc: DateTimeOffset.UtcNow);

                await _repository.UpsertReadingProgressAsync(completed, ct).ConfigureAwait(false);
            }
            else
            {
                await _repository.DeleteReadingProgressAsync(chapter.Id, ct).ConfigureAwait(false);
            }

            RaiseLibraryDataChanged();
        }, cancellationToken);
    }

    /// <summary>
    /// Computes total disk bytes used by cached cover thumbnails off the UI thread.
    /// </summary>
    public Task<long> CalculateCoverCacheSizeBytesAsync(
        string coverCacheDirectory,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(coverCacheDirectory) || !Directory.Exists(coverCacheDirectory))
            {
                return 0L;
            }

            long totalBytes = 0;
            foreach (string file in Directory.EnumerateFiles(coverCacheDirectory, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    totalBytes += new FileInfo(file).Length;
                }
                catch
                {
                    // Skip transient or unreadable files.
                }
            }

            return totalBytes;
        }, cancellationToken);

    /// <summary>
    /// Deletes cached cover thumbnails on disk and clears the in-memory cover bitmap cache off the UI thread.
    /// </summary>
    public Task ClearCoverCacheAsync(
        string coverCacheDirectory,
        AsyncCoverImageLoader coverLoader,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coverLoader);

        return Task.Run(async () =>
        {
            using var linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await AcquireScanGateAsync(ct).ConfigureAwait(false);
            try
            {
                coverLoader.ClearMemoryCache();

                if (!string.IsNullOrWhiteSpace(coverCacheDirectory) && Directory.Exists(coverCacheDirectory))
                {
                    foreach (string file in Directory.EnumerateFiles(coverCacheDirectory, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            File.Delete(file);
                        }
                        catch
                        {
                            // Ignore locked files; best-effort cleanup.
                        }
                    }
                }

                RaiseLibraryDataChanged();
            }
            finally
            {
                ReleaseScanGate();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Exports a WAL-safe standalone SQLite backup of the library database off the UI thread.
    /// </summary>
    public Task ExportDatabaseBackupAsync(string destinationPath, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using ShutdownTokenLease linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await AcquireScanGateAsync(ct).ConfigureAwait(false);
            try
            {
                await _backupService.ExportBackupAsync(destinationPath, ct).ConfigureAwait(false);
            }
            finally
            {
                ReleaseScanGate();
            }
        }, cancellationToken);

    /// <summary>
    /// Validates and restores a SQLite backup into the active database off the UI thread,
    /// then refreshes all library views.
    /// </summary>
    public Task RestoreDatabaseBackupAsync(string sourcePath, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using ShutdownTokenLease linkedCts = CreateLinkedShutdownTokenSource(cancellationToken);
            CancellationToken ct = linkedCts.Token;

            await AcquireScanGateAsync(ct).ConfigureAwait(false);
            try
            {
                await _backupService.RestoreBackupAsync(sourcePath, ct).ConfigureAwait(false);
                IReadOnlyList<LibraryRoot> restoredRoots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
                _folderWatcher?.UpdateRoots(restoredRoots);
                RaiseLibraryDataChanged();
            }
            finally
            {
                ReleaseScanGate();
            }
        }, cancellationToken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        IsScanning = false;
        ScanStatusText = string.Empty;
        _shutdownCts.Cancel();
        ReleaseScanGateRef();
    }

    private async Task ScanRootsInternalAsync(IReadOnlyList<LibraryRoot> roots, CancellationToken cancellationToken)
    {
        await AcquireScanGateAsync(cancellationToken).ConfigureAwait(false);
        var warnings = new List<string>();
        try
        {
            for (int i = 0; i < roots.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LibraryRoot root = roots[i];
                string prefix = roots.Count > 1 ? $"({i + 1}/{roots.Count}) " : string.Empty;

                UpdateScanState(true, $"{prefix}Scanning {root.Name}...", warnings);
                ScanResult scanResult = await _scanner.ScanAsync(root, cancellationToken).ConfigureAwait(false);
                if (scanResult.Warnings.Count > 0)
                {
                    warnings.AddRange(scanResult.Warnings);
                }

                // Notify immediately after scan so newly discovered series appear while covers generate.
                RaiseLibraryDataChanged();

                UpdateScanState(true, $"{prefix}Syncing covers for {root.Name}...", warnings);
                CoverSyncResult coverResult = await _coverSyncService.SyncLibraryRootAsync(
                    root,
                    forceRegenerate: false,
                    cancellationToken).ConfigureAwait(false);
                if (coverResult.Warnings.Count > 0)
                {
                    warnings.AddRange(coverResult.Warnings);
                }

                if (coverResult.Updated > 0)
                {
                    RaiseLibraryDataChanged();
                }
            }

            string finalStatus = warnings.Count > 0
                ? $"Scan finished with {warnings.Count} warning{(warnings.Count == 1 ? string.Empty : "s")}"
                : string.Empty;
            UpdateScanState(false, finalStatus, warnings);
        }
        catch (OperationCanceledException)
        {
            UpdateScanState(false, string.Empty, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add(ex.Message);
            UpdateScanState(false, $"Scan failed: {ex.Message}", warnings);
        }
        finally
        {
            ReleaseScanGate();
        }
    }

    private void UpdateScanState(bool isScanning, string statusText, IReadOnlyList<string> warnings)
    {
        IsScanning = isScanning;
        ScanStatusText = statusText;
        LastWarnings = warnings.ToArray();

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ScanStateChanged?.Invoke(this, new LibraryScanStateChangedEventArgs(isScanning, statusText, LastWarnings));
    }

    private bool TryAddScanGateRef()
    {
        while (true)
        {
            int current = Volatile.Read(ref _scanGateRefCount);
            if (current <= 0 || Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _scanGateRefCount, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    private async Task AcquireScanGateAsync(CancellationToken cancellationToken)
    {
        if (!TryAddScanGateRef())
        {
            throw new OperationCanceledException(cancellationToken);
        }

        try
        {
            await _scanGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            ReleaseScanGateRef();
            throw;
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            ReleaseScanGate();
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private void ReleaseScanGate()
    {
        _scanGate.Release();
        ReleaseScanGateRef();
    }

    private void ReleaseScanGateRef()
    {
        if (Interlocked.Decrement(ref _scanGateRefCount) == 0)
        {
            _scanGate.Dispose();
            _shutdownCts.Dispose();
        }
    }

    private ShutdownTokenLease CreateLinkedShutdownTokenSource(CancellationToken cancellationToken)
    {
        if (!TryAddScanGateRef())
        {
            throw new OperationCanceledException(cancellationToken);
        }

        try
        {
            var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
            return new ShutdownTokenLease(this, linked);
        }
        catch
        {
            ReleaseScanGateRef();
            throw;
        }
    }

    private void RaiseLibraryDataChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        LibraryDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class ShutdownTokenLease(LibraryOrchestrator owner, CancellationTokenSource linked) : IDisposable
    {
        private LibraryOrchestrator? _owner = owner;

        public CancellationToken Token => linked.Token;

        public void Dispose()
        {
            linked.Dispose();
            Interlocked.Exchange(ref _owner, null)?.ReleaseScanGateRef();
        }
    }
}
