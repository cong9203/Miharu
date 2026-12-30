using Miharu.Infrastructure.Imaging;
using SkiaSharp;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Generates compact (<c>&lt;= 200px</c>) WebP first-page thumbnails for download jobs under
/// <c>%LocalAppData%\Miharu\cache\download-thumbs\{jobId}.webp</c> so completed cards preserve
/// crisp thumbnails even after temporary staging directories are cleaned up.
/// </summary>
public sealed class DownloadThumbnailHelper
{
    public const int MaxThumbnailDimension = 200;
    public const int ThumbnailWebpQuality = 82;

    private readonly SkiaPageDecoder _pageDecoder;

    public DownloadThumbnailHelper(string? thumbnailCacheDirectory = null, SkiaPageDecoder? pageDecoder = null)
    {
        ThumbnailCacheDirectory = string.IsNullOrWhiteSpace(thumbnailCacheDirectory)
            ? GetDefaultThumbnailCacheDirectory()
            : Path.GetFullPath(thumbnailCacheDirectory);
        _pageDecoder = pageDecoder ?? new SkiaPageDecoder();
    }

    public string ThumbnailCacheDirectory { get; }

    public static string GetDefaultThumbnailCacheDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Miharu", "cache", "download-thumbs");
    }

    public string GetExpectedThumbnailPath(Guid jobId) =>
        Path.Combine(ThumbnailCacheDirectory, $"{jobId:N}.webp");

    /// <summary>
    /// Decodes <paramref name="sourceImagePath"/> off-thread, scales it within <c>200x200</c>,
    /// and atomically writes a WebP thumbnail. Returns <see langword="null"/> if decoding fails.
    /// </summary>
    public async Task<string?> TryGenerateThumbnailAsync(
        Guid jobId,
        string sourceImagePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
        {
            return null;
        }

        string destinationPath = GetExpectedThumbnailPath(jobId);
        if (File.Exists(destinationPath) && new FileInfo(destinationPath).Length > 0)
        {
            return destinationPath;
        }

        string tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(ThumbnailCacheDirectory);

            await using var sourceStream = new FileStream(
                sourceImagePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 32 * 1024,
                useAsync: true);

            using SKBitmap scaled = _pageDecoder.DecodeScaledBitmap(
                sourceStream,
                MaxThumbnailDimension,
                MaxThumbnailDimension);

            using SKImage image = SKImage.FromBitmap(scaled)
                ?? throw new InvalidOperationException("Failed to create SKImage for download thumbnail.");
            using SKData? encoded = image.Encode(SKEncodedImageFormat.Webp, ThumbnailWebpQuality);
            if (encoded is null || encoded.IsEmpty)
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await using (var outStream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16 * 1024,
                useAsync: true))
            {
                encoded.SaveTo(outStream);
                await outStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            return destinationPath;
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch
        {
            TryDeleteFile(tempPath);
            return null;
        }
    }

    public static void TryDeleteThumbnail(string? thumbnailPath)
    {
        if (string.IsNullOrWhiteSpace(thumbnailPath))
        {
            return;
        }

        TryDeleteFile(thumbnailPath);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore best-effort cleanup failure.
        }
    }
}
