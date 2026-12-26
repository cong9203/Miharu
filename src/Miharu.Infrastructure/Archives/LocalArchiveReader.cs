using System.IO.Compression;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Inspects <c>CBZ</c>/<c>ZIP</c> archives directly via their Central Directory without extracting files to disk.
/// Enforces <see cref="ArchiveSecurityGuard"/> checks on every entry.
/// </summary>
public sealed class LocalArchiveReader
{
    public static readonly IReadOnlySet<string> SupportedImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp"
    };

    private readonly ArchiveSecurityOptions _securityOptions;

    public LocalArchiveReader(ArchiveSecurityOptions? securityOptions = null)
    {
        _securityOptions = securityOptions ?? ArchiveSecurityOptions.Default;
    }

    /// <summary>
    /// Gets the active security options.
    /// </summary>
    public ArchiveSecurityOptions SecurityOptions => _securityOptions;

    /// <summary>
    /// Returns <see langword="true"/> when the file path uses a supported archive extension (<c>.cbz</c> or <c>.zip</c>).
    /// </summary>
    public static bool IsSupportedArchive(string path)
    {
        var ext = Path.GetExtension(path);
        return string.Equals(ext, ".cbz", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns <see langword="true"/> when the file path uses a supported image extension (<c>.jpg</c>, <c>.jpeg</c>, <c>.png</c>, <c>.webp</c>).
    /// </summary>
    public static bool IsSupportedImage(string path) =>
        SupportedImageExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Reads the naturally sorted page list and optional <c>ComicInfo.xml</c> metadata directly from the archive Central Directory.
    /// </summary>
    public ArchiveInspectionResult Inspect(string archivePath, IMetadataParser? metadataParser = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

        using var fileStream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false);

        ArchiveSecurityGuard.ValidateEntryCount(archive.Entries.Count, _securityOptions);

        var rawPages = new List<(string NormalizedPath, long Length)>();
        ZipArchiveEntry? comicInfoEntry = null;
        var comicInfoDepth = int.MaxValue;

        foreach (var entry in archive.Entries)
        {
            var normalizedPath = ArchiveSecurityGuard.ValidateEntryPath(entry.FullName);
            if (normalizedPath.EndsWith('/') || ArchiveSecurityGuard.IsIgnoredMetadataEntry(normalizedPath))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(normalizedPath), "ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
            {
                var depth = normalizedPath.Count(static c => c == '/');
                if (depth < comicInfoDepth)
                {
                    comicInfoDepth = depth;
                    comicInfoEntry = entry;
                }

                continue;
            }

            if (!IsSupportedImage(normalizedPath))
            {
                continue;
            }

            ArchiveSecurityGuard.ValidateEntrySize(entry, _securityOptions.MaxEntryUncompressedBytes, _securityOptions);
            rawPages.Add((normalizedPath, entry.Length));
        }

        rawPages.Sort(static (a, b) =>
            NaturalStringComparer.OrdinalIgnoreCase.Compare(a.NormalizedPath, b.NormalizedPath));

        var pages = new List<PageEntry>(rawPages.Count);
        for (var i = 0; i < rawPages.Count; i++)
        {
            var (path, length) = rawPages[i];
            pages.Add(new PageEntry(i, Path.GetFileName(path), path, length));
        }

        ComicInfoMetadata? metadata = null;
        if (comicInfoEntry is not null && metadataParser is not null)
        {
            ArchiveSecurityGuard.ValidateEntrySize(
                comicInfoEntry,
                _securityOptions.MaxMetadataUncompressedBytes,
                _securityOptions);

            using var entryStream = comicInfoEntry.Open();
            using var bounded = new BoundedReadStream(
                entryStream,
                _securityOptions.MaxMetadataUncompressedBytes,
                comicInfoEntry.FullName);

            using var memory = new MemoryStream();
            bounded.CopyTo(memory);
            memory.Position = 0;
            metadata = metadataParser.Parse(memory);
        }

        return new ArchiveInspectionResult(pages, metadata);
    }

    /// <summary>
    /// Opens a deterministically disposable, size-bounded stream for a single entry inside the archive.
    /// </summary>
    public Stream OpenEntryStream(string archivePath, string normalizedEntryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        var expectedPath = ArchiveSecurityGuard.ValidateEntryPath(normalizedEntryPath);

        var fileStream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        ZipArchive? archive = null;
        Stream? rawStream = null;
        try
        {
            archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false);
            ArchiveSecurityGuard.ValidateEntryCount(archive.Entries.Count, _securityOptions);

            ZipArchiveEntry? match = null;
            foreach (var entry in archive.Entries)
            {
                var currentNormalized = ArchiveSecurityGuard.ValidateEntryPath(entry.FullName);
                if (string.Equals(currentNormalized, expectedPath, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match is null)
            {
                throw new FileNotFoundException(
                    $"Page entry '{normalizedEntryPath}' was not found in archive '{archivePath}'.",
                    normalizedEntryPath);
            }

            ArchiveSecurityGuard.ValidateEntrySize(match, _securityOptions.MaxEntryUncompressedBytes, _securityOptions);
            rawStream = match.Open();
            return new BoundedReadStream(rawStream, _securityOptions.MaxEntryUncompressedBytes, match.FullName, archive);
        }
        catch
        {
            rawStream?.Dispose();
            if (archive is not null)
            {
                archive.Dispose();
            }
            else
            {
                fileStream.Dispose();
            }

            throw;
        }
    }
}

/// <summary>
/// Holds the page list and optional <c>ComicInfo.xml</c> metadata discovered while inspecting an archive.
/// </summary>
public sealed record ArchiveInspectionResult(
    IReadOnlyList<PageEntry> Pages,
    ComicInfoMetadata? Metadata);
