using System.Globalization;
using System.Text;

namespace Miharu.Core.Downloads;

/// <summary>
/// Token values used when resolving per-source subfolder templates.
/// </summary>
public sealed record DownloadTemplateContext(
    string? Title,
    string? Artist,
    string? Id,
    string? Chapter,
    string? Site);

/// <summary>
/// Pure path template resolver, deterministic page file renamer, Windows filename sanitizer,
/// path-traversal guard, output collision disambiguator, and library-root containment checker.
/// </summary>
public static class DownloadPathTemplateResolver
{
    public const int DefaultMaxSegmentLength = 100;

    public const string DefaultPixivPattern = "{Artist}/{Id} - {Title}";
    public const string DefaultMangaDexPattern = "{Title}/{Chapter}";
    public const string DefaultHitomiPattern = "{Title}";
    public const string DefaultOtherPattern = "{Site}/{Title}";

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<char> InvalidWindowsChars =
    [
        '<', '>', ':', '"', '/', '\\', '|', '?', '*'
    ];

    public static DownloadSourceRule GetDefaultRule(DownloadSourceKind sourceKind) => sourceKind switch
    {
        DownloadSourceKind.Pixiv => new DownloadSourceRule(DownloadOutputFormat.NoCompression, DefaultPixivPattern),
        DownloadSourceKind.MangaDex => new DownloadSourceRule(DownloadOutputFormat.Cbz, DefaultMangaDexPattern),
        DownloadSourceKind.Hitomi => new DownloadSourceRule(DownloadOutputFormat.Cbz, DefaultHitomiPattern),
        _ => new DownloadSourceRule(DownloadOutputFormat.NoCompression, DefaultOtherPattern)
    };

    public static string GetDefaultSubfolderPattern(DownloadSourceKind sourceKind) =>
        GetDefaultRule(sourceKind).SubfolderPattern;

    /// <summary>
    /// Resolves a per-source subfolder template underneath <paramref name="baseDirectory"/>,
    /// sanitizing invalid Windows characters, blocking <c>..</c> traversal, clamping long segments,
    /// and guaranteeing the returned full path remains strictly inside <paramref name="baseDirectory"/>.
    /// </summary>
    public static string ResolveOutputPath(
        string baseDirectory,
        string? template,
        DownloadTemplateContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(context);

        string normalizedBase = Path.GetFullPath(baseDirectory);
        string effectiveTemplate = string.IsNullOrWhiteSpace(template) ? DefaultHitomiPattern : template.Trim();

        string safeTitle = SanitizeInlineToken(context.Title, fallback: "Untitled");
        string safeArtist = SanitizeInlineToken(context.Artist, fallback: "Unknown Artist");
        string safeId = SanitizeInlineToken(context.Id, fallback: "0");
        string safeChapter = SanitizeInlineToken(context.Chapter, fallback: "Chapter");
        string safeSite = SanitizeInlineToken(context.Site, fallback: "Other");

        string[] rawSegments = effectiveTemplate.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sanitizedSegments = new List<string>(rawSegments.Length);

        foreach (string rawSegment in rawSegments)
        {
            if (rawSegment == "." || rawSegment == "..")
            {
                continue;
            }

            string substituted = ReplaceToken(rawSegment, "{Title}", safeTitle);
            substituted = ReplaceToken(substituted, "{Artist}", safeArtist);
            substituted = ReplaceToken(substituted, "{Id}", safeId);
            substituted = ReplaceToken(substituted, "{Chapter}", safeChapter);
            substituted = ReplaceToken(substituted, "{Site}", safeSite);

            string cleanSegment = SanitizeFileNameSegment(substituted, fallback: string.Empty, maxLength: DefaultMaxSegmentLength);
            if (!string.IsNullOrWhiteSpace(cleanSegment))
            {
                sanitizedSegments.Add(cleanSegment);
            }
        }

        if (sanitizedSegments.Count == 0)
        {
            sanitizedSegments.Add(SanitizeFileNameSegment(safeTitle, fallback: "Untitled", maxLength: DefaultMaxSegmentLength));
        }

        string combined = normalizedBase;
        foreach (string segment in sanitizedSegments)
        {
            combined = Path.Combine(combined, segment);
        }

        string fullResolved = Path.GetFullPath(combined);
        if (!IsPathInsideRoot(fullResolved, normalizedBase))
        {
            throw new InvalidOperationException(
                $"Resolved download path '{fullResolved}' escapes base download directory '{normalizedBase}'.");
        }

        return fullResolved;
    }

    /// <summary>
    /// Formats a deterministic destination page filename per <see cref="DownloadFileNamingFormat"/>,
    /// zero-padding numbers to at least 3 digits (expanding automatically for 1,000+ pages)
    /// and ensuring uniqueness within <paramref name="usedFileNames"/>.
    /// </summary>
    public static string FormatPageFileName(
        int oneBasedPageIndex,
        int totalPages,
        string originalFileName,
        DownloadFileNamingFormat format,
        ISet<string>? usedFileNames = null)
    {
        int clampedIndex = Math.Max(1, oneBasedPageIndex);
        int width = Math.Max(3, Math.Max(clampedIndex, totalPages).ToString(CultureInfo.InvariantCulture).Length);
        string paddedNumber = clampedIndex.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');

        string rawName = Path.GetFileName(originalFileName?.Trim() ?? string.Empty);
        string rawExt = Path.GetExtension(rawName);
        string safeExt = SanitizeExtension(rawExt);
        string rawStem = Path.GetFileNameWithoutExtension(rawName);
        string safeStem = SanitizeFileNameSegment(rawStem, fallback: paddedNumber, maxLength: 80);

        string baseStem = format switch
        {
            DownloadFileNamingFormat.Original => safeStem,
            DownloadFileNamingFormat.Number => paddedNumber,
            DownloadFileNamingFormat.NumberPlusOriginal => $"{paddedNumber} - {safeStem}",
            _ => paddedNumber
        };

        baseStem = SanitizeFileNameSegment(baseStem, fallback: paddedNumber, maxLength: DefaultMaxSegmentLength);
        string candidate = $"{baseStem}{safeExt}";

        if (usedFileNames is null)
        {
            return candidate;
        }

        if (usedFileNames.Add(candidate))
        {
            return candidate;
        }

        int suffix = 2;
        while (true)
        {
            string disambiguated = $"{baseStem} ({suffix.ToString(CultureInfo.InvariantCulture)}){safeExt}";
            if (usedFileNames.Add(disambiguated))
            {
                return disambiguated;
            }

            suffix++;
        }
    }

    /// <summary>
    /// Sanitizes an individual file or directory path segment for Windows NTFS safety.
    /// </summary>
    public static string SanitizeFileNameSegment(
        string? raw,
        string fallback = "Untitled",
        int maxLength = DefaultMaxSegmentLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var builder = new StringBuilder(raw.Length);
        bool previousWasSpace = false;

        foreach (char ch in raw)
        {
            if (ch < 0x20 || ch == 0x7F || InvalidWindowsChars.Contains(ch))
            {
                if (!previousWasSpace)
                {
                    builder.Append(' ');
                    previousWasSpace = true;
                }

                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    builder.Append(' ');
                    previousWasSpace = true;
                }

                continue;
            }

            builder.Append(ch);
            previousWasSpace = false;
        }

        string cleaned = builder.ToString();

        // Strip any embedded parent-traversal sequences ("..") and re-collapse whitespace cleanly.
        while (cleaned.Contains("..", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("..", " ", StringComparison.Ordinal);
        }

        cleaned = CollapseWhitespace(cleaned).Trim().TrimStart('.').TrimEnd('.', ' ').Trim();

        // Guard against explicit traversal dots
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == "..")
        {
            return fallback;
        }

        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd('.', ' ');
        }

        if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == "..")
        {
            return fallback;
        }

        // Escape Windows reserved device names (e.g., CON, NUL, COM1, LPT1)
        string stemForDeviceCheck = Path.GetFileNameWithoutExtension(cleaned);
        if (WindowsReservedNames.Contains(cleaned) || WindowsReservedNames.Contains(stemForDeviceCheck))
        {
            cleaned = $"_{cleaned}";
        }

        return cleaned;
    }

    /// <summary>
    /// Disambiguates an existing directory path cleanly (<c>Folder (2)</c>, <c>Folder (3)</c>, ...)
    /// so completed downloads never clobber existing folders.
    /// </summary>
    public static string ResolveUniqueDirectoryPath(string targetDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);

        string fullTarget = Path.GetFullPath(targetDirectory);
        if (!Directory.Exists(fullTarget) && !File.Exists(fullTarget))
        {
            return fullTarget;
        }

        string? parent = Path.GetDirectoryName(fullTarget);
        string name = Path.GetFileName(fullTarget);

        int counter = 2;
        while (true)
        {
            string candidateName = $"{name} ({counter.ToString(CultureInfo.InvariantCulture)})";
            string candidate = string.IsNullOrEmpty(parent)
                ? candidateName
                : Path.Combine(parent, candidateName);

            if (!Directory.Exists(candidate) && !File.Exists(candidate))
            {
                return candidate;
            }

            counter++;
        }
    }

    /// <summary>
    /// Disambiguates an existing archive file path cleanly (<c>Title (2).cbz</c>, <c>Title (3).cbz</c>, ...)
    /// so completed downloads never overwrite existing archives.
    /// </summary>
    public static string ResolveUniqueFilePath(string targetFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFilePath);

        string fullTarget = Path.GetFullPath(targetFilePath);
        if (!File.Exists(fullTarget) && !Directory.Exists(fullTarget))
        {
            return fullTarget;
        }

        string? parent = Path.GetDirectoryName(fullTarget);
        string stem = Path.GetFileNameWithoutExtension(fullTarget);
        string extension = Path.GetExtension(fullTarget);

        int counter = 2;
        while (true)
        {
            string candidateName = $"{stem} ({counter.ToString(CultureInfo.InvariantCulture)}){extension}";
            string candidate = string.IsNullOrEmpty(parent)
                ? candidateName
                : Path.Combine(parent, candidateName);

            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }

            counter++;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="outputPath"/> resides inside any configured
    /// Library root folder (enforcing a strict directory-separator boundary).
    /// </summary>
    public static bool IsPathInsideAnyLibraryRoot(string? outputPath, IEnumerable<string> libraryRootPaths)
    {
        if (string.IsNullOrWhiteSpace(outputPath) || libraryRootPaths is null)
        {
            return false;
        }

        string normalizedOutput;
        try
        {
            normalizedOutput = Path.GetFullPath(outputPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception)
        {
            return false;
        }

        foreach (string root in libraryRootPaths)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (IsPathEqualOrInsideRoot(normalizedOutput, normalizedRoot))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // Ignore malformed root paths.
            }
        }

        return false;
    }

    private static string CollapseWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        bool prevSpace = false;
        foreach (char ch in input)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static string SanitizeInlineToken(string? raw, string fallback) =>
        SanitizeFileNameSegment(raw, fallback: fallback, maxLength: DefaultMaxSegmentLength);

    private static string ReplaceToken(string input, string token, string value) =>
        input.Replace(token, value, StringComparison.OrdinalIgnoreCase);

    private static string SanitizeExtension(string? rawExt)
    {
        if (string.IsNullOrWhiteSpace(rawExt))
        {
            return ".jpg";
        }

        string cleaned = rawExt.Trim().ToLowerInvariant();
        if (!cleaned.StartsWith('.'))
        {
            cleaned = $".{cleaned}";
        }

        var sb = new StringBuilder(cleaned.Length);
        sb.Append('.');
        for (int i = 1; i < cleaned.Length && sb.Length < 10; i++)
        {
            char c = cleaned[i];
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(c);
            }
        }

        return sb.Length > 1 ? sb.ToString() : ".jpg";
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="fullPath"/> is strictly inside <paramref name="fullRoot"/>.
    /// </summary>
    public static bool IsPathInsideRoot(string fullPath, string fullRoot)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(fullRoot))
        {
            return false;
        }

        string normalizedPath = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedRoot = Path.GetFullPath(fullRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string rootWithSeparator = normalizedRoot + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPathEqualOrInsideRoot(string normalizedPath, string normalizedRoot)
    {
        if (string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string rootWithSeparator = normalizedRoot + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
    }
}
