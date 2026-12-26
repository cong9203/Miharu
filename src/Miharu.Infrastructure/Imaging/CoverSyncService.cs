using System.Collections.Concurrent;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Asynchronously populates missing or stale series cover thumbnails and dominant colors
/// using bounded concurrency without interrupting other series if an individual cover fails.
/// </summary>
public sealed class CoverSyncService
{
    private readonly ILibraryRepository _repository;
    private readonly ICoverCacheService _coverCacheService;
    private readonly int _maxConcurrency;

    public CoverSyncService(
        ILibraryRepository repository,
        ICoverCacheService coverCacheService,
        int? maxConcurrency = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(coverCacheService);

        _repository = repository;
        _coverCacheService = coverCacheService;
        _maxConcurrency = Math.Max(1, maxConcurrency ?? Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
    }

    /// <summary>
    /// Synchronizes cover thumbnails and dominant colors for all series under the given <see cref="LibraryRoot"/>.
    /// </summary>
    public async Task<CoverSyncResult> SyncLibraryRootAsync(
        LibraryRoot root,
        bool forceRegenerate = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        var seriesList = await _repository.GetSeriesByRootAsync(root.Id, cancellationToken).ConfigureAwait(false);
        return await SyncSeriesAsync(root, seriesList, forceRegenerate, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CoverSyncResult> SyncSeriesAsync(
        LibraryRoot root,
        IReadOnlyList<Series> seriesList,
        bool forceRegenerate,
        CancellationToken cancellationToken)
    {
        var updated = 0;
        var skipped = 0;
        var failed = 0;
        var warnings = new ConcurrentBag<string>();

        using var throttle = new SemaphoreSlim(_maxConcurrency, _maxConcurrency);

        var tasks = seriesList.Select(async series =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var expectedPath = _coverCacheService.GetExpectedCoverPath(series.Id);
                var cacheExists = HasNonEmptyFile(expectedPath);

                if (!forceRegenerate &&
                    cacheExists &&
                    string.Equals(series.CoverPath, expectedPath, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(series.DominantColorHex))
                {
                    Interlocked.Increment(ref skipped);
                    return;
                }

                var seriesDir = ResolveSeriesDirectory(root, series);
                var chapters = await _repository.GetChaptersBySeriesAsync(series.Id, cancellationToken).ConfigureAwait(false);

                var cover = await _coverCacheService.GenerateOrGetCoverAsync(
                    series,
                    seriesDir,
                    chapters,
                    forceRegenerate,
                    cancellationToken).ConfigureAwait(false);

                if (cover is null)
                {
                    Interlocked.Increment(ref skipped);
                    return;
                }

                await _repository.UpdateSeriesCoverAsync(
                    series.Id,
                    cover.CoverPath,
                    cover.DominantColorHex,
                    DateTimeOffset.UtcNow,
                    cancellationToken).ConfigureAwait(false);

                Interlocked.Increment(ref updated);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                warnings.Add($"Failed to generate cover for series '{series.Title}': {ex.Message}");
            }
            finally
            {
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return new CoverSyncResult(updated, skipped, failed, warnings.ToList());
    }

    private static string? ResolveSeriesDirectory(LibraryRoot root, Series series)
    {
        if (series.SourceType != SourceType.Local || string.IsNullOrWhiteSpace(root.Path))
        {
            return null;
        }

        var relative = series.ExternalId.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(Path.GetFullPath(root.Path), relative);
    }

    private static bool HasNonEmptyFile(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length > 0;
    }
}
