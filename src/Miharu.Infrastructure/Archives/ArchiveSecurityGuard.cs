using System.IO.Compression;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Enforces path traversal and Zip Bomb security checks on <c>CBZ</c>/<c>ZIP</c> archives.
/// </summary>
public static class ArchiveSecurityGuard
{
    private static readonly char[] ForbiddenWindowsChars = ['<', '>', '"', '|', '?', '*'];

    /// <summary>
    /// Validates that the archive entry count does not exceed <see cref="ArchiveSecurityOptions.MaxEntryCount"/>.
    /// </summary>
    public static void ValidateEntryCount(int entryCount, ArchiveSecurityOptions? options = null)
    {
        var opts = options ?? ArchiveSecurityOptions.Default;
        if (entryCount < 0 || entryCount > opts.MaxEntryCount)
        {
            throw new ArchiveSecurityException(
                $"Archive entry count ({entryCount}) exceeds the maximum allowed limit of {opts.MaxEntryCount}.");
        }
    }

    /// <summary>
    /// Validates that an archive entry path contains no path traversal segments, rooted paths,
    /// drive prefixes, UNC paths, NUL bytes, or invalid characters.
    /// </summary>
    public static string ValidateEntryPath(string entryFullName)
    {
        if (string.IsNullOrWhiteSpace(entryFullName))
        {
            throw new ArchiveSecurityException("Archive entry path is empty.");
        }

        if (entryFullName.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArchiveSecurityException("Archive entry path contains a NUL byte.");
        }

        foreach (var ch in entryFullName)
        {
            if (ch < 0x20)
            {
                throw new ArchiveSecurityException($"Archive entry path '{entryFullName}' contains control characters.");
            }
        }

        if (entryFullName.StartsWith('/') || entryFullName.StartsWith('\\'))
        {
            throw new ArchiveSecurityException($"Archive entry path '{entryFullName}' must not be rooted.");
        }

        if (entryFullName.Contains(':', StringComparison.Ordinal))
        {
            throw new ArchiveSecurityException(
                $"Archive entry path '{entryFullName}' must not contain drive prefixes or alternate data stream separators.");
        }

        if (entryFullName.IndexOfAny(ForbiddenWindowsChars) >= 0)
        {
            throw new ArchiveSecurityException($"Archive entry path '{entryFullName}' contains invalid characters.");
        }

        var normalized = entryFullName.Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.None);
        foreach (var segment in segments)
        {
            if (segment == "..")
            {
                throw new ArchiveSecurityException(
                    $"Archive entry path '{entryFullName}' contains a forbidden parent directory traversal segment ('..').");
            }
        }

        return normalized;
    }

    /// <summary>
    /// Validates an entry's declared uncompressed size and compression ratio against configured limits.
    /// </summary>
    public static void ValidateEntrySize(
        ZipArchiveEntry entry,
        long maxUncompressedBytes,
        ArchiveSecurityOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateEntrySize(entry.FullName, entry.Length, entry.CompressedLength, maxUncompressedBytes, options);
    }

    /// <summary>
    /// Validates declared uncompressed and compressed sizes against configured limits.
    /// </summary>
    public static void ValidateEntrySize(
        string entryFullName,
        long uncompressedLength,
        long compressedLength,
        long maxUncompressedBytes,
        ArchiveSecurityOptions? options = null)
    {
        var opts = options ?? ArchiveSecurityOptions.Default;

        if (uncompressedLength < 0 || compressedLength < 0)
        {
            throw new ArchiveSecurityException($"Archive entry '{entryFullName}' reports invalid negative size metadata.");
        }

        if (uncompressedLength > maxUncompressedBytes)
        {
            throw new ArchiveSecurityException(
                $"Archive entry '{entryFullName}' exceeds maximum allowed uncompressed size ({uncompressedLength} > {maxUncompressedBytes} bytes).");
        }

        if (uncompressedLength > opts.CompressionRatioCheckThresholdBytes)
        {
            if (compressedLength <= 0)
            {
                throw new ArchiveSecurityException(
                    $"Archive entry '{entryFullName}' has suspicious zero compressed size for {uncompressedLength} uncompressed bytes.");
            }

            var ratio = (double)uncompressedLength / compressedLength;
            if (ratio > opts.MaxCompressionRatio)
            {
                throw new ArchiveSecurityException(
                    $"Archive entry '{entryFullName}' exceeds maximum allowed compression ratio ({ratio:F1}x > {opts.MaxCompressionRatio:F1}x).");
            }
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the normalized archive path represents an ignored macOS metadata entry.
    /// </summary>
    public static bool IsIgnoredMetadataEntry(string normalizedEntryPath) =>
        normalizedEntryPath.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetFileName(normalizedEntryPath), ".DS_Store", StringComparison.OrdinalIgnoreCase);
}
