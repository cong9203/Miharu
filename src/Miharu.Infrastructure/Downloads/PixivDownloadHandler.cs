using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Miharu.Core.Downloads;
using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Native C# Pixiv downloader reusing Miharu's authenticated <see cref="IPixivAuthService"/>,
/// <see cref="IPixivApiClient"/>, and <see cref="IPixivImageClient"/> with byte-level progress,
/// rolling speed telemetry, instant pause/cancel, resumable staging, and single-page / Ugoira safety.
/// </summary>
public sealed partial class PixivDownloadHandler : IDownloadSourceHandler
{
    private const long ProgressReportIntervalMs = 100;

    private readonly IPixivAuthService _authService;
    private readonly IPixivApiClient _apiClient;
    private readonly IPixivImageClient _imageClient;
    private readonly DownloadThumbnailHelper _thumbnailHelper;

    public PixivDownloadHandler(
        IPixivAuthService authService,
        IPixivApiClient apiClient,
        IPixivImageClient imageClient,
        DownloadThumbnailHelper thumbnailHelper)
    {
        ArgumentNullException.ThrowIfNull(authService);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageClient);
        ArgumentNullException.ThrowIfNull(thumbnailHelper);

        _authService = authService;
        _apiClient = apiClient;
        _imageClient = imageClient;
        _thumbnailHelper = thumbnailHelper;
    }

    public DownloadSourceKind SourceKind => DownloadSourceKind.Pixiv;

    public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.Pixiv;

    public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
        DownloadJob job,
        string stagingDirectory,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentNullException.ThrowIfNull(callbacks);

        if (!_authService.HasRefreshToken)
        {
            throw new InvalidOperationException("Pixiv OAuth Refresh Token is required. Add it in Settings -> Online Sources.");
        }

        long artworkId = ResolveArtworkId(job);
        PixivArtwork artwork = await _apiClient.GetArtworkDetailAsync(artworkId, cancellationToken).ConfigureAwait(false);

        List<string> pageUrls = ResolveDownloadPageUrls(artwork);
        if (pageUrls.Count == 0)
        {
            throw new InvalidOperationException($"Pixiv artwork #{artworkId.ToString(CultureInfo.InvariantCulture)} has no downloadable image URLs.");
        }

        string title = string.IsNullOrWhiteSpace(artwork.Title)
            ? $"Pixiv Artwork #{artworkId.ToString(CultureInfo.InvariantCulture)}"
            : artwork.Title.Trim();
        string? artist = string.IsNullOrWhiteSpace(artwork.Artist?.Name) ? null : artwork.Artist.Name.Trim();
        IReadOnlyList<string> tags = ExtractTags(artwork.Tags);
        string? summary = CleanCaptionSummary(artwork.Caption);
        string idText = artwork.Id.ToString(CultureInfo.InvariantCulture);

        callbacks.OnMetadataResolved(new DownloadMetadataUpdate(
            Title: title,
            Artist: artist,
            Tags: tags,
            TotalPages: pageUrls.Count,
            ExternalItemId: idText,
            ChapterLabel: null,
            SiteName: "Pixiv",
            Summary: summary));

        Directory.CreateDirectory(stagingDirectory);

        var stagedFiles = new List<DownloadStagedFile>(pageUrls.Count);
        var plan = new List<(string ImageUrl, string StagedPath, string OriginalFileName)>(pageUrls.Count);
        long existingBytes = 0;
        int existingCompleted = 0;

        for (int i = 0; i < pageUrls.Count; i++)
        {
            string url = pageUrls[i];
            string originalName = ExtractOriginalFileName(url, artworkId, i);
            string safeOriginal = DownloadPathTemplateResolver.SanitizeFileNameSegment(
                Path.GetFileNameWithoutExtension(originalName),
                fallback: $"{idText}_p{i.ToString(CultureInfo.InvariantCulture)}",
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

        return new DownloadSourceExecutionResult(
            StagedFiles: stagedFiles,
            Title: title,
            Artist: artist,
            Tags: tags,
            ExternalItemId: idText,
            ChapterLabel: null,
            SiteName: "Pixiv",
            Summary: summary);
    }

    private static long ResolveArtworkId(DownloadJob job)
    {
        if (!string.IsNullOrWhiteSpace(job.ExternalItemId) &&
            long.TryParse(job.ExternalItemId, NumberStyles.None, CultureInfo.InvariantCulture, out long externalId) &&
            externalId > 0)
        {
            return externalId;
        }

        if (PixivUrlParser.TryParse(job.SourceUrl, out PixivUrlTarget? parsed) &&
            parsed is { Kind: PixivUrlKind.Artwork, NumericId: > 0 })
        {
            return parsed.NumericId.Value;
        }

        throw new InvalidOperationException($"Could not determine Pixiv artwork ID from '{job.SourceUrl}'.");
    }

    private static List<string> ResolveDownloadPageUrls(PixivArtwork artwork)
    {
        var urls = new List<string>();
        if (artwork.Pages is { Count: > 0 })
        {
            foreach (PixivPageImageUrls? page in artwork.Pages)
            {
                if (page is null)
                {
                    continue;
                }

                string resolved = page.ResolveUrl(PixivReadingQuality.Original, artwork.IsUgoira);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    urls.Add(resolved);
                }
            }
        }

        // Single-page / Ugoira safety fallback when API returns empty page array but has ThumbnailUrl.
        if (urls.Count == 0 && !string.IsNullOrWhiteSpace(artwork.ThumbnailUrl))
        {
            urls.Add(artwork.ThumbnailUrl);
        }

        return urls;
    }

    private static IReadOnlyList<string> ExtractTags(IReadOnlyList<PixivTag>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return [];
        }

        var result = new List<string>(tags.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (PixivTag tag in tags)
        {
            string value = !string.IsNullOrWhiteSpace(tag.TranslatedName)
                ? tag.TranslatedName.Trim()
                : tag.Name?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(value) && seen.Add(value))
            {
                result.Add(value);
            }
        }

        return result;
    }

    private static string? CleanCaptionSummary(string? rawCaption)
    {
        if (string.IsNullOrWhiteSpace(rawCaption))
        {
            return null;
        }

        string withLineBreaks = LineBreakTagRegex().Replace(rawCaption, "\n");
        string stripped = HtmlTagRegex().Replace(withLineBreaks, string.Empty);
        string decoded = WebUtility.HtmlDecode(stripped).Trim();
        return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
    }

    private static string ExtractOriginalFileName(string imageUrl, long artworkId, int zeroBasedIndex)
    {
        if (Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? uri))
        {
            string lastSegment = Path.GetFileName(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(lastSegment))
            {
                return Uri.UnescapeDataString(lastSegment);
            }
        }

        return $"{artworkId.ToString(CultureInfo.InvariantCulture)}_p{zeroBasedIndex.ToString(CultureInfo.InvariantCulture)}.jpg";
    }

    private static string NormalizeImageExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return ".jpg";
        }

        string lower = ext.Trim().ToLowerInvariant();
        return lower is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" or ".avif" or ".jxl"
            ? lower
            : ".jpg";
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LineBreakTagRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();
}
