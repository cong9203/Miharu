using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Infrastructure.Archives;
using SkiaSharp;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Generates and caches aspect-preserving WebP cover thumbnails atomically without modifying user library folders,
/// and extracts a contrast-safe adaptive dominant color (<c>#RRGGBB</c>) for each series.
/// </summary>
public sealed class SkiaCoverPipeline : ICoverCacheService
{
    private static readonly string[] CoverBaseNames = ["cover"];

    private readonly ICachePathProvider _cachePathProvider;
    private readonly IMangaSource _mangaSource;
    private readonly SkiaPageDecoder _pageDecoder;
    private readonly SkiaDominantColorExtractor _colorExtractor;
    private readonly CoverPipelineOptions _options;

    public SkiaCoverPipeline(
        ICachePathProvider cachePathProvider,
        IMangaSource mangaSource,
        SkiaPageDecoder? pageDecoder = null,
        SkiaDominantColorExtractor? colorExtractor = null,
        CoverPipelineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cachePathProvider);
        ArgumentNullException.ThrowIfNull(mangaSource);

        _cachePathProvider = cachePathProvider;
        _mangaSource = mangaSource;
        _options = options ?? CoverPipelineOptions.Default;
        _pageDecoder = pageDecoder ?? new SkiaPageDecoder();
        _colorExtractor = colorExtractor ?? new SkiaDominantColorExtractor(_pageDecoder, _options);
    }

    /// <inheritdoc />
    public string GetExpectedCoverPath(Guid seriesId) =>
        Path.Combine(_cachePathProvider.CoverCacheDirectory, $"{seriesId:N}.webp");

    /// <inheritdoc />
    public async Task<CoverMetadataResult?> GenerateOrGetCoverAsync(
        Series series,
        string? seriesDirectoryPath,
        IReadOnlyList<Chapter> chapters,
        bool forceRegenerate = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(chapters);
        cancellationToken.ThrowIfCancellationRequested();

        var expectedPath = GetExpectedCoverPath(series.Id);

        if (!forceRegenerate && HasNonEmptyFile(expectedPath))
        {
            if (!string.IsNullOrWhiteSpace(series.DominantColorHex))
            {
                return new CoverMetadataResult(expectedPath, series.DominantColorHex);
            }

            await using var cachedStream = new FileStream(
                expectedPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            var extractedHex = _colorExtractor.ExtractDominantColorHex(cachedStream);
            return new CoverMetadataResult(expectedPath, extractedHex);
        }

        // Priority 1: explicit cover.{jpg,jpeg,png,webp} inside the series directory.
        var explicitCoverPath = FindExplicitCoverFile(seriesDirectoryPath);
        if (explicitCoverPath is not null)
        {
            await using var coverStream = new FileStream(
                explicitCoverPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            return await GenerateCoverFromStreamAsync(series.Id, coverStream, cancellationToken).ConfigureAwait(false);
        }

        // Priority 2: page 0 of the first naturally-sorted chapter via IPageProvider.
        var orderedChapters = chapters
            .OrderBy(static c => c.VolumeNumber is null ? 1 : 0)
            .ThenBy(static c => c.VolumeNumber)
            .ThenBy(static c => c.ChapterNumber is null ? 1 : 0)
            .ThenBy(static c => c.ChapterNumber)
            .ThenBy(static c => c.SortKey, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var chapter in orderedChapters)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IPageProvider provider = _mangaSource.CreatePageProvider(chapter);
            using var disposableProvider = provider as IDisposable;

            var pages = await provider.GetPagesAsync(cancellationToken).ConfigureAwait(false);
            if (pages.Count == 0)
            {
                continue;
            }

            if (provider is IDirectSkiaPageProvider directProvider)
            {
                using SKBitmap bitmap = await directProvider
                    .RenderPageBitmapAsync(pages[0], _options.MaxWidth, _options.MaxHeight, cancellationToken)
                    .ConfigureAwait(false);
                return await GenerateCoverFromBitmapAsync(series.Id, bitmap, cancellationToken).ConfigureAwait(false);
            }

            await using var pageStream = await provider.OpenPageStreamAsync(pages[0], cancellationToken).ConfigureAwait(false);
            return await GenerateCoverFromStreamAsync(series.Id, pageStream, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<CoverMetadataResult> GenerateCoverFromStreamAsync(
        Guid seriesId,
        Stream imageStream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        cancellationToken.ThrowIfCancellationRequested();

        using var bitmap = _pageDecoder.DecodeScaledBitmap(imageStream, _options.MaxWidth, _options.MaxHeight);
        return await GenerateCoverFromBitmapAsync(seriesId, bitmap, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CoverMetadataResult> GenerateCoverFromBitmapAsync(
        Guid seriesId,
        SKBitmap bitmap,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_cachePathProvider.CoverCacheDirectory);

        var dominantHex = _colorExtractor.ExtractDominantColorHex(bitmap);

        using var image = SKImage.FromBitmap(bitmap)
            ?? throw new InvalidOperationException("Failed to create SKImage from scaled cover bitmap.");
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, _options.WebpQuality);
        if (encoded is null || encoded.IsEmpty)
        {
            throw new InvalidOperationException("Failed to encode cover thumbnail as WebP.");
        }

        var destinationPath = GetExpectedCoverPath(seriesId);
        var tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using (var tempFile = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16_384,
                useAsync: true))
            {
                await using var encodedStream = encoded.AsStream(streamDisposesData: false);
                await encodedStream.CopyToAsync(tempFile, cancellationToken).ConfigureAwait(false);
                await tempFile.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            return new CoverMetadataResult(destinationPath, dominantHex);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of abandoned temp file.
                }
            }
        }
    }

    private static string? FindExplicitCoverFile(string? seriesDirectoryPath)
    {
        if (string.IsNullOrWhiteSpace(seriesDirectoryPath) || !Directory.Exists(seriesDirectoryPath))
        {
            return null;
        }

        foreach (var file in Directory.EnumerateFiles(seriesDirectoryPath, "*", SearchOption.TopDirectoryOnly))
        {
            if (!SupportedMediaFormats.IsSupportedReaderImageFile(file))
            {
                continue;
            }

            var nameWithoutExt = Path.GetFileNameWithoutExtension(file);
            if (CoverBaseNames.Contains(nameWithoutExt, StringComparer.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        return null;
    }

    private static bool HasNonEmptyFile(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length > 0;
    }
}
