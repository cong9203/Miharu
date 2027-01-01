namespace Miharu.Core.Models;

/// <summary>
/// Canonical registry of supported image, archive, and chapter container extensions shared across layers.
/// Preserves distinct sets for local reader/scanner indexing versus downloader ingestion.
/// </summary>
public static class SupportedMediaFormats
{
    /// <summary>
    /// Image extensions supported by the local reader, archive reader, scanner, cover pipeline, and drag-and-drop.
    /// </summary>
    public static readonly IReadOnlySet<string> ReaderImageExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp"
        };

    /// <summary>
    /// Image extensions accepted by the downloader post-processor and provider handlers.
    /// </summary>
    public static readonly IReadOnlySet<string> DownloadImageExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp",
            ".gif",
            ".bmp",
            ".avif",
            ".jxl"
        };

    /// <summary>
    /// Supported comic archive container extensions.
    /// </summary>
    public static readonly IReadOnlySet<string> ArchiveExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz",
            ".zip",
            ".cbr",
            ".cb7"
        };

    /// <summary>
    /// Supported single-file chapter container extensions (archives plus PDF).
    /// </summary>
    public static readonly IReadOnlySet<string> ChapterFileExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz",
            ".zip",
            ".cbr",
            ".cb7",
            ".pdf"
        };

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> uses a supported local reader image extension.
    /// </summary>
    public static bool IsSupportedReaderImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ReaderImageExtensions.Contains(ext);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> uses a supported downloader image extension.
    /// </summary>
    public static bool IsSupportedDownloadImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && DownloadImageExtensions.Contains(ext);
    }

    /// <summary>
    /// Trims, lowercases, and normalizes a raw image extension (with or without a leading dot).
    /// Falls back to <paramref name="defaultExtension"/> when missing or unsupported for downloads.
    /// </summary>
    public static string NormalizeDownloadImageExtension(string? extension, string defaultExtension = ".jpg")
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return defaultExtension;
        }

        string trimmed = extension.Trim().ToLowerInvariant();
        if (!trimmed.StartsWith('.'))
        {
            trimmed = "." + trimmed;
        }

        return DownloadImageExtensions.Contains(trimmed) ? trimmed : defaultExtension;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> uses a supported archive extension (<c>.cbz</c>, <c>.zip</c>, <c>.cbr</c>, <c>.cb7</c>).
    /// </summary>
    public static bool IsSupportedArchiveFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ArchiveExtensions.Contains(ext);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> uses the <c>.pdf</c> extension.
    /// </summary>
    public static bool IsSupportedPdfFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> is a supported single-file comic/PDF container.
    /// </summary>
    public static bool IsSupportedChapterFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ChapterFileExtensions.Contains(ext);
    }
}
