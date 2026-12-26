using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Imaging;

namespace Miharu.Desktop.Services;

/// <summary>
/// Immutable snapshot of library roots, series, progress summaries, and continue-reading entries
/// loaded off the UI thread.
/// </summary>
public sealed record LibrarySnapshot(
    IReadOnlyList<LibraryRoot> Roots,
    IReadOnlyList<Series> Series,
    IReadOnlyDictionary<Guid, SeriesProgressSummary> ProgressBySeries,
    IReadOnlyList<ContinueReadingItem> ContinueReading);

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
/// Coordinates off-thread SQLite library queries, deduplicated background scanning,
/// WebP cover synchronization, and change notifications for Desktop ViewModels.
/// </summary>
public sealed class LibraryOrchestrator : IDisposable
{
    private readonly ILibraryRepository _repository;
    private readonly ILibraryScanner _scanner;
    private readonly CoverSyncService _coverSyncService;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly CancellationTokenSource _shutdownCts = new();
    private int _fullRescanQueuedOrRunning;
    private bool _disposed;

    public LibraryOrchestrator(
        ILibraryRepository repository,
        ILibraryScanner scanner,
        CoverSyncService coverSyncService)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(coverSyncService);

        _repository = repository;
        _scanner = scanner;
        _coverSyncService = coverSyncService;
    }

    public bool IsScanning { get; private set; }

    public string ScanStatusText { get; private set; } = string.Empty;

    public IReadOnlyList<string> LastWarnings { get; private set; } = [];

    public event EventHandler<LibraryScanStateChangedEventArgs>? ScanStateChanged;

    public event EventHandler? LibraryDataChanged;

    public event EventHandler<SeriesFavoriteChangedEventArgs>? SeriesFavoriteChanged;

    /// <summary>
    /// Loads all library roots, series, aggregate chapter progress, and continue-reading entries off the UI thread.
    /// </summary>
    public Task<LibrarySnapshot> LoadSnapshotAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
            CancellationToken ct = linkedCts.Token;

            IReadOnlyList<LibraryRoot> roots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
            IReadOnlyList<Series> series = await _repository.GetAllSeriesAsync(ct).ConfigureAwait(false);
            IReadOnlyList<SeriesProgressSummary> summaries = await _repository.GetSeriesProgressSummariesAsync(ct).ConfigureAwait(false);
            IReadOnlyList<ContinueReadingItem> continueReading = await _repository.GetContinueReadingAsync(limit: 24, ct).ConfigureAwait(false);

            Dictionary<Guid, SeriesProgressSummary> progressMap = summaries.ToDictionary(static s => s.SeriesId);
            return new LibrarySnapshot(roots, series, progressMap, continueReading);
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

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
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
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
            CancellationToken ct = linkedCts.Token;

            await _repository.DeleteLibraryRootAsync(rootId, ct).ConfigureAwait(false);
            RaiseLibraryDataChanged();
        }, cancellationToken);

    /// <summary>
    /// Scans all configured library roots and synchronizes covers off the UI thread.
    /// Concurrent full-rescan calls are deduplicated while a full rescan is already active.
    /// </summary>
    public Task RescanAllAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _fullRescanQueuedOrRunning, 1, 0) != 0)
        {
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
                CancellationToken ct = linkedCts.Token;

                IReadOnlyList<LibraryRoot> roots = await _repository.GetLibraryRootsAsync(ct).ConfigureAwait(false);
                if (roots.Count == 0)
                {
                    UpdateScanState(false, string.Empty, []);
                    return;
                }

                await ScanRootsInternalAsync(roots, ct).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Exchange(ref _fullRescanQueuedOrRunning, 0);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Persists a series favorite toggle off the UI thread and broadcasts the change.
    /// </summary>
    public Task SetFavoriteAsync(Guid seriesId, bool isFavorite, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
            CancellationToken ct = linkedCts.Token;

            await _repository.SetSeriesFavoriteAsync(seriesId, isFavorite, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            SeriesFavoriteChanged?.Invoke(this, new SeriesFavoriteChangedEventArgs(seriesId, isFavorite));
        }, cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownCts.Cancel();
        _shutdownCts.Dispose();
        _scanGate.Dispose();
    }

    private async Task ScanRootsInternalAsync(IReadOnlyList<LibraryRoot> roots, CancellationToken cancellationToken)
    {
        await _scanGate.WaitAsync(cancellationToken).ConfigureAwait(false);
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
            _scanGate.Release();
        }
    }

    private void UpdateScanState(bool isScanning, string statusText, IReadOnlyList<string> warnings)
    {
        IsScanning = isScanning;
        ScanStatusText = statusText;
        LastWarnings = warnings.ToArray();
        ScanStateChanged?.Invoke(this, new LibraryScanStateChangedEventArgs(isScanning, statusText, LastWarnings));
    }

    private void RaiseLibraryDataChanged() => LibraryDataChanged?.Invoke(this, EventArgs.Empty);
}
