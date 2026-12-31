using Miharu.Core.Downloads;

namespace Miharu.Core.Models;

/// <summary>
/// Classification of a launch argument or drag-and-drop target.
/// </summary>
public enum LaunchTargetKind
{
    Unsupported = 0,
    LocalFile = 1,
    LocalImageFolder = 2,
    Url = 3
}

/// <summary>
/// Result of classifying a batch of CLI arguments or drag-and-drop payloads.
/// </summary>
public sealed record LaunchBatchClassification(
    IReadOnlyList<string> LocalPaths,
    IReadOnlyList<ClassifiedDownloadUrl> Urls,
    int UnsupportedCount)
{
    public bool HasLocalTargets => LocalPaths.Count > 0;
    public bool HasUrls => Urls.Count > 0;
    public bool HasAnySupported => LocalPaths.Count > 0 || Urls.Count > 0;
}

/// <summary>
/// Pure, Native AOT-safe classifier shared by CLI/IPC single-instance activation and window drag-and-drop.
/// </summary>
public static class LaunchTargetClassifier
{
    public static readonly IReadOnlySet<string> SupportedImageExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp"
        };

    public static readonly IReadOnlySet<string> SupportedArchiveExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz",
            ".zip",
            ".cbr",
            ".cb7"
        };

    public static readonly IReadOnlySet<string> SupportedChapterFileExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cbz",
            ".zip",
            ".cbr",
            ".cb7",
            ".pdf"
        };

    /// <summary>
    /// Returns <see langword="true"/> when the path uses a supported archive extension (<c>.cbz</c>, <c>.zip</c>, <c>.cbr</c>, <c>.cb7</c>).
    /// </summary>
    public static bool IsSupportedArchiveFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return SupportedArchiveExtensions.Contains(Path.GetExtension(path));
    }

    /// <summary>
    /// Returns <see langword="true"/> when the path uses the <c>.pdf</c> extension.
    /// </summary>
    public static bool IsSupportedPdfFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns <see langword="true"/> when the path is a supported single-file comic/PDF container.
    /// </summary>
    public static bool IsSupportedChapterFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return SupportedChapterFileExtensions.Contains(Path.GetExtension(path));
    }

    /// <summary>
    /// Returns <see langword="true"/> when the path uses a supported image extension (<c>.jpg</c>, <c>.jpeg</c>, <c>.png</c>, <c>.webp</c>).
    /// </summary>
    public static bool IsSupportedImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return SupportedImageExtensions.Contains(Path.GetExtension(path));
    }

    /// <summary>
    /// Sanitizes raw Windows Explorer / CLI path strings, removing surrounding quotes and stray trailing quotes or backslashes.
    /// </summary>
    public static string SanitizePathArgument(string? rawArg)
    {
        if (string.IsNullOrWhiteSpace(rawArg))
        {
            return string.Empty;
        }

        string trimmed = rawArg.Trim();

        // Strip matching or stray outer quotes from shell verbs.
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1].Trim();
        }
        else
        {
            trimmed = trimmed.Trim('"').Trim();
        }

        // Windows command-line parsing can turn `"C:\Folder\"` into `C:\Folder"` -> already trimmed above.
        // Preserve root paths like `C:\` while stripping redundant trailing separators from non-root paths.
        if (trimmed.Length > 3 &&
            (trimmed.EndsWith('\\') || trimmed.EndsWith('/')))
        {
            bool isUncRoot = trimmed.StartsWith(@"\\", StringComparison.Ordinal) &&
                             trimmed.TrimEnd('\\', '/').Split('\\', StringSplitOptions.RemoveEmptyEntries).Length <= 2;
            if (!isUncRoot)
            {
                trimmed = trimmed.TrimEnd('\\', '/');
            }
        }

        // Re-append separator on bare drive letter (e.g., "C:" -> "C:\").
        if (trimmed.Length == 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
        {
            trimmed += Path.DirectorySeparatorChar;
        }

        return trimmed;
    }

    /// <summary>
    /// Returns <see langword="true"/> if the directory exists and contains at least one supported image file (top-level).
    /// </summary>
    public static bool DirectoryContainsSupportedImage(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        try
        {
            if (!Directory.Exists(directoryPath))
            {
                return false;
            }

            foreach (string file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly))
            {
                if (IsSupportedImageFile(file))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// Attempts to extract the <c>URL=</c> target from a Windows <c>.url</c> internet shortcut file.
    /// </summary>
    public static bool TryExtractInternetShortcutUrl(string? filePath, out string? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(filePath) ||
            !string.Equals(Path.GetExtension(filePath), ".url", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length > 32 * 1024)
            {
                return false;
            }

            foreach (string rawLine in File.ReadLines(filePath))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = line[4..].Trim();
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        url = candidate;
                        return true;
                    }
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// Classifies a single local filesystem path.
    /// </summary>
    public static LaunchTargetKind ClassifyLocalPath(
        string? rawPath,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? directoryHasImages = null)
    {
        string sanitized = SanitizePathArgument(rawPath);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return LaunchTargetKind.Unsupported;
        }

        Func<string, bool> checkFile = fileExists ?? File.Exists;
        Func<string, bool> checkDir = directoryExists ?? Directory.Exists;
        Func<string, bool> checkDirImages = directoryHasImages ?? DirectoryContainsSupportedImage;

        if (checkFile(sanitized))
        {
            return IsSupportedChapterFile(sanitized)
                ? LaunchTargetKind.LocalFile
                : LaunchTargetKind.Unsupported;
        }

        if (checkDir(sanitized))
        {
            return checkDirImages(sanitized)
                ? LaunchTargetKind.LocalImageFolder
                : LaunchTargetKind.Unsupported;
        }

        return LaunchTargetKind.Unsupported;
    }

    /// <summary>
    /// Classifies a mixed batch of CLI arguments, dropped file/folder paths, or dropped URL text blocks.
    /// </summary>
    public static LaunchBatchClassification ClassifyArguments(
        IReadOnlyList<string>? rawArgs,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? directoryHasImages = null,
        Func<string, string?>? internetShortcutResolver = null)
    {
        if (rawArgs is null || rawArgs.Count == 0)
        {
            return new LaunchBatchClassification([], [], 0);
        }

        Func<string, bool> checkFile = fileExists ?? File.Exists;
        Func<string, bool> checkDir = directoryExists ?? Directory.Exists;
        Func<string, bool> checkDirImages = directoryHasImages ?? DirectoryContainsSupportedImage;

        var localPaths = new List<string>();
        var urls = new List<ClassifiedDownloadUrl>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int unsupportedCount = 0;

        foreach (string rawArg in rawArgs)
        {
            if (string.IsNullOrWhiteSpace(rawArg))
            {
                continue;
            }

            // Skip bare CLI flags if any are ever passed by shell/Velopack.
            string trimmedRaw = rawArg.Trim();
            if (trimmedRaw.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            // Multi-line text drop (e.g., multiple URLs copied from browser/notes).
            if (trimmedRaw.Contains('\n', StringComparison.Ordinal) || trimmedRaw.Contains('\r', StringComparison.Ordinal))
            {
                IReadOnlyList<string> candidates = DownloadUrlClassifier.ExtractCandidateUrls(trimmedRaw);
                if (candidates.Count == 0)
                {
                    unsupportedCount++;
                    continue;
                }

                foreach (string candidate in candidates)
                {
                    if (TryClassifyStrictHttpUrl(candidate, out ClassifiedDownloadUrl? classified) && classified is not null)
                    {
                        if (seenUrls.Add(classified.CanonicalUrl))
                        {
                            urls.Add(classified);
                        }
                    }
                    else
                    {
                        unsupportedCount++;
                    }
                }

                continue;
            }

            string sanitized = SanitizePathArgument(trimmedRaw);
            LaunchTargetKind localKind = ClassifyLocalPath(sanitized, checkFile, checkDir, checkDirImages);
            if (localKind is LaunchTargetKind.LocalFile or LaunchTargetKind.LocalImageFolder)
            {
                if (seenPaths.Add(sanitized))
                {
                    localPaths.Add(sanitized);
                }

                continue;
            }

            // Handle Windows .url internet shortcut files dragged from browser address bar or Desktop.
            if (checkFile(sanitized) &&
                string.Equals(Path.GetExtension(sanitized), ".url", StringComparison.OrdinalIgnoreCase))
            {
                string? targetUrl = internetShortcutResolver is not null
                    ? internetShortcutResolver(sanitized)
                    : (TryExtractInternetShortcutUrl(sanitized, out string? extracted) ? extracted : null);

                if (!string.IsNullOrWhiteSpace(targetUrl) &&
                    TryClassifyStrictHttpUrl(targetUrl, out ClassifiedDownloadUrl? shortcutClassified) &&
                    shortcutClassified is not null)
                {
                    if (seenUrls.Add(shortcutClassified.CanonicalUrl))
                    {
                        urls.Add(shortcutClassified);
                    }

                    continue;
                }
            }

            // Strict HTTP/HTTPS URL classification (avoid misclassifying arbitrary filenames like "notes.txt" as URLs).
            IReadOnlyList<string> lineTokens = DownloadUrlClassifier.ExtractCandidateUrls(trimmedRaw);
            bool matchedAnyUrl = false;
            foreach (string token in lineTokens)
            {
                if (TryClassifyStrictHttpUrl(token, out ClassifiedDownloadUrl? urlClassified) && urlClassified is not null)
                {
                    matchedAnyUrl = true;
                    if (seenUrls.Add(urlClassified.CanonicalUrl))
                    {
                        urls.Add(urlClassified);
                    }
                }
            }

            if (!matchedAnyUrl)
            {
                unsupportedCount++;
            }
        }

        return new LaunchBatchClassification(localPaths, urls, unsupportedCount);
    }

    /// <summary>
    /// Classifies only explicit <c>http://</c> or <c>https://</c> URLs via <see cref="DownloadUrlClassifier"/>
    /// so bare local filenames (e.g., <c>readme.txt</c>) are never mistaken for web URLs.
    /// </summary>
    public static bool TryClassifyStrictHttpUrl(string? candidate, out ClassifiedDownloadUrl? classified)
    {
        classified = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim().Trim('"', '\'', '<', '>', ',', ';');
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return DownloadUrlClassifier.TryClassify(trimmed, out classified);
    }
}
