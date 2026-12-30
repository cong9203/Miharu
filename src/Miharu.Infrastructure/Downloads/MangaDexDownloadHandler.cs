using System.Diagnostics;
using System.Globalization;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Native C# MangaDex chapter downloader using <see cref="IMangaDexApiClient"/> and
/// <see cref="IMangaDexImageClient"/> via MangaDex@Home with byte-level progress,
/// rolling speed telemetry, instant pause/resume (skipping staged pages), and WebP thumbnailing.
/// </summary>
public sealed class MangaDexDownloadHandler : IDownloadSourceHandler
{
    private const long ProgressReportIntervalMs = 100;

    private readonly IMangaDexApiClient _apiClient;
    private readonly IMangaDexImageClient _imageClient;
    private readonly DownloadThumbnailHelper _thumbnailHelper;
    private readonly Func<MangaDexReadingQuality> _qualityProvider;

    public MangaDexDownloadHandler(
        IMangaDexApiClient apiClient,
        IMangaDexImageClient imageClient,
        DownloadThumbnailHelper thumbnailHelper,
        Func<MangaDexReadingQuality> qualityProvider)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageClient);
        ArgumentNullException.ThrowIfNull(thumbnailHelper);
        ArgumentNullException.ThrowIfNull(qualityProvider);

        _apiClient = apiClient;
        _imageClient = imageClient;
        _thumbnailHelper = thumbnailHelper;
        _qualityProvider = qualityProvider;
    }

    public DownloadSourceKind SourceKind => DownloadSourceKind.MangaDex;

    public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.MangaDex;

    public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
        DownloadJob job,
        string stagingDirectory,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentNullException.ThrowIfNull(callbacks);

        string chapterId = ResolveChapterId(job);
        MangaDexChapterMetadataResult metadata = await _apiClient
            .GetChapterWithMangaAsync(chapterId, cancellationToken)
            .ConfigureAwait(false);

        MangaDexChapter chapter = metadata.Chapter;
        MangaDexManga? manga = metadata.Manga;

        if (chapter.IsExternalOnly)
        {
            throw new InvalidOperationException("This chapter is hosted externally on another site and cannot be downloaded from MangaDex.");
        }

        MangaDexAtHomeServer atHome = await _apiClient
            .GetAtHomeServerAsync(chapterId, cancellationToken)
            .ConfigureAwait(false);

        MangaDexReadingQuality quality = _qualityProvider();
        IReadOnlyList<string> pageUrls = atHome.ResolvePageUrls(quality);
        if (pageUrls.Count == 0)
        {
            throw new InvalidOperationException($"MangaDex chapter '{chapterId}' has no downloadable pages.");
        }

        string mangaTitle = !string.IsNullOrWhiteSpace(manga?.Title)
            ? manga.Title.Trim()
            : (!string.IsNullOrWhiteSpace(job.Title) ? job.Title.Trim() : $"MangaDex #{chapterId[..Math.Min(8, chapterId.Length)]}");

        string? artist = !string.IsNullOrWhiteSpace(manga?.PrimaryCreator)
            ? manga.PrimaryCreator.Trim()
            : job.Artist;

        string chapterLabel = !string.IsNullOrWhiteSpace(job.ChapterLabel)
            ? job.ChapterLabel.Trim()
            : chapter.ShortChapterLabel;

        IReadOnlyList<string> tags = manga?.Tags is { Count: > 0 }
            ? manga.Tags.Select(static t => t.Name).Where(static n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : job.Tags;

        string? summary = !string.IsNullOrWhiteSpace(manga?.Description)
            ? manga.Description.Trim()
            : job.Summary;

        string jobDisplayTitle = $"{mangaTitle} — {chapterLabel}";

        callbacks.OnMetadataResolved(new DownloadMetadataUpdate(
            Title: jobDisplayTitle,
            Artist: artist,
            Tags: tags,
            TotalPages: pageUrls.Count,
            ExternalItemId: chapterId,
            ChapterLabel: chapterLabel,
            SiteName: "MangaDex",
            Summary: summary));

        Directory.CreateDirectory(stagingDirectory);

        var stagedFiles = new List<DownloadStagedFile>(pageUrls.Count);
        var plan = new List<(string ImageUrl, string StagedPath, string OriginalFileName)>(pageUrls.Count);
        long existingBytes = 0;
        int existingCompleted = 0;

        for (int i = 0; i < pageUrls.Count; i++)
        {
            string url = pageUrls[i];
            string originalName = ExtractOriginalFileName(url, i);
            string safeOriginal = DownloadPathTemplateResolver.SanitizeFileNameSegment(
                Path.GetFileNameWithoutExtension(originalName),
                fallback: $"page_{(i + 1).ToString("D3", CultureInfo.InvariantCulture)}",
                maxLength: 72);
            string ext = NormalizeImageExtension(Path.GetExtension(originalName));
            string cleanOriginalFileName = $"{safeOriginal}{ext}";
            string stagedFileName = $"page_{(i + 1).ToString("D5", CultureInfo.InvariantCulture)}_{cleanOriginalFileName}";
            string stagedPath = Path.Combine(stagingDirectory, stagedFileName);

            plan.Add((url, stagedPath, cleanOriginalFileName));

            if (File.Exists(stagedPath))
            {
                var info = new FileInfo(stagedPath);
                if (info.Length > 0)
                {
                    existingBytes += info.Length;
                    existingCompleted++;
                }
            }
        }

        long totalDownloadedBytes = existingBytes;
        int completedPages = existingCompleted;
        var speedTracker = new RollingSpeedTracker();
        var stopwatch = Stopwatch.StartNew();
        long lastReportMs = -ProgressReportIntervalMs;
        bool thumbnailGenerated = !string.IsNullOrWhiteSpace(job.ThumbnailPath) && File.Exists(job.ThumbnailPath);

        callbacks.OnProgress(new DownloadProgressUpdate(
            CompletedPages: completedPages,
            TotalPages: pageUrls.Count,
            DownloadedBytes: totalDownloadedBytes,
            BytesPerSecond: 0));

        for (int i = 0; i < plan.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (string imageUrl, string stagedPath, string originalFileName) = plan[i];

            bool alreadyCompleted = File.Exists(stagedPath) && new FileInfo(stagedPath).Length > 0;
            if (!alreadyCompleted)
            {
                await _imageClient.DownloadImageToFileAsync(
                    imageUrl: imageUrl,
                    destinationPath: stagedPath,
                    onBytesReceived: chunkBytes =>
                    {
                        long nowMs = stopwatch.ElapsedMilliseconds;
                        long updatedBytes = Interlocked.Add(ref totalDownloadedBytes, chunkBytes);
                        double speed = speedTracker.RecordBytes(chunkBytes, nowMs);

                        long prev = Volatile.Read(ref lastReportMs);
                        if (nowMs - prev >= ProgressReportIntervalMs &&
                            Interlocked.CompareExchange(ref lastReportMs, nowMs, prev) == prev)
                        {
                            callbacks.OnProgress(new DownloadProgressUpdate(
                                CompletedPages: Volatile.Read(ref completedPages),
                                TotalPages: pageUrls.Count,
                                DownloadedBytes: updatedBytes,
                                BytesPerSecond: speed));
                        }
                    },
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                int updatedPages = Interlocked.Increment(ref completedPages);
                long nowDoneMs = stopwatch.ElapsedMilliseconds;
                Volatile.Write(ref lastReportMs, nowDoneMs);
                callbacks.OnProgress(new DownloadProgressUpdate(
                    CompletedPages: updatedPages,
                    TotalPages: pageUrls.Count,
                    DownloadedBytes: Volatile.Read(ref totalDownloadedBytes),
                    BytesPerSecond: speedTracker.GetCurrentSpeed(nowDoneMs)));
            }

            if (!thumbnailGenerated && i == 0 && File.Exists(stagedPath))
            {
                string? thumbPath = await _thumbnailHelper
                    .TryGenerateThumbnailAsync(job.Id, stagedPath, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(thumbPath))
                {
                    thumbnailGenerated = true;
                    callbacks.OnThumbnailAvailable(thumbPath);
                }
            }

            stagedFiles.Add(new DownloadStagedFile(stagedPath, originalFileName));
        }

        // Return mangaTitle (without chapter suffix) for {Title}/{Chapter} template resolution,
        // while keeping ChapterLabel populated for {Chapter}.
        return new DownloadSourceExecutionResult(
            StagedFiles: stagedFiles,
            Title: mangaTitle,
            Artist: artist,
            Tags: tags,
            ExternalItemId: chapterId,
            ChapterLabel: chapterLabel,
            SiteName: "MangaDex",
            Summary: summary);
    }

    private static string ResolveChapterId(DownloadJob job)
    {
        if (MangaDexUrlParser.TryParse(job.SourceUrl, out MangaDexUrlTarget? parsed) &&
            parsed is { Kind: MangaDexUrlKind.Chapter })
        {
            return parsed.Id;
        }

        if (!string.IsNullOrWhiteSpace(job.ExternalItemId) &&
            Guid.TryParse(job.ExternalItemId.Trim(), out Guid externalGuid))
        {
            return externalGuid.ToString("D");
        }

        throw new InvalidOperationException($"Could not determine MangaDex chapter ID from '{job.SourceUrl}'.");
    }

    private static string ExtractOriginalFileName(string imageUrl, int zeroBasedIndex)
    {
        if (Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? uri))
        {
            string lastSegment = Path.GetFileName(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(lastSegment))
            {
                return Uri.UnescapeDataString(lastSegment);
            }
        }

        return $"page_{(zeroBasedIndex + 1).ToString("D3", CultureInfo.InvariantCulture)}.jpg";
    }

    private static string NormalizeImageExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return ".jpg";
        }

        string lower = ext.Trim().ToLowerInvariant();
        return lower is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" or ".avif"
            ? lower
            : ".jpg";
    }
}
