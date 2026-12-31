using System.IO.Compression;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Infrastructure.Archives.Pdf;
using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Readers;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Supported local archive container formats detected by magic header bytes (with extension fallback).
/// </summary>
public enum LocalArchiveFormat
{
    Unknown = 0,
    Zip = 1,
    Rar = 2,
    SevenZip = 3,
    Pdf = 4
}

/// <summary>
/// Inspects <c>CBZ</c>/<c>ZIP</c>, <c>CBR</c> (RAR/RAR5), and <c>CB7</c> (7-Zip) archives directly
/// without extracting files to disk, enforcing <see cref="ArchiveSecurityGuard"/> checks on every entry.
/// Provides RAM-bounded sequential extraction sessions for solid <c>.cb7</c>/<c>.cbr</c> archives.
/// </summary>
public sealed class LocalArchiveReader
{
    public static readonly IReadOnlySet<string> SupportedImageExtensions = LaunchTargetClassifier.SupportedImageExtensions;

    public static readonly IReadOnlySet<string> SupportedArchiveExtensions = LaunchTargetClassifier.SupportedArchiveExtensions;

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
    /// Returns <see langword="true"/> when the file path uses a supported comic archive extension
    /// (<c>.cbz</c>, <c>.zip</c>, <c>.cbr</c>, or <c>.cb7</c>).
    /// </summary>
    public static bool IsSupportedArchive(string path) =>
        SupportedArchiveExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Returns <see langword="true"/> when the file path uses the <c>.pdf</c> extension.
    /// </summary>
    public static bool IsSupportedPdf(string path) => PdfDocumentReader.IsPdfFile(path);

    /// <summary>
    /// Returns <see langword="true"/> when the file path is any supported single-file chapter container
    /// (<c>.cbz</c>, <c>.zip</c>, <c>.cbr</c>, <c>.cb7</c>, or <c>.pdf</c>).
    /// </summary>
    public static bool IsSupportedChapterFile(string path) =>
        IsSupportedArchive(path) || IsSupportedPdf(path);

    /// <summary>
    /// Returns <see langword="true"/> when the file path uses a supported image extension (<c>.jpg</c>, <c>.jpeg</c>, <c>.png</c>, <c>.webp</c>).
    /// </summary>
    public static bool IsSupportedImage(string path) =>
        SupportedImageExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Detects the container format using file magic bytes first, falling back to the file extension.
    /// Handles real-world misnamed archives (e.g., ZIP renamed to <c>.cbr</c> or RAR renamed to <c>.cbz</c>).
    /// </summary>
    public static LocalArchiveFormat DetectFormat(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (File.Exists(filePath))
        {
            Span<byte> header = stackalloc byte[8];
            int bytesRead;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bytesRead = fs.Read(header);
            }

            // ZIP: PK\x03\x04, PK\x05\x06 (empty), PK\x07\x08 (spanned)
            if (bytesRead >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
                ((header[2] == 0x03 && header[3] == 0x04) ||
                 (header[2] == 0x05 && header[3] == 0x06) ||
                 (header[2] == 0x07 && header[3] == 0x08)))
            {
                return LocalArchiveFormat.Zip;
            }

            // RAR4 / RAR5: "Rar!\x1A\x07"
            if (bytesRead >= 6 &&
                header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 &&
                header[3] == 0x21 && header[4] == 0x1A && header[5] == 0x07)
            {
                return LocalArchiveFormat.Rar;
            }

            // 7-Zip: 37 7A BC AF 27 1C
            if (bytesRead >= 6 &&
                header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC &&
                header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C)
            {
                return LocalArchiveFormat.SevenZip;
            }

            // PDF: "%PDF-"
            if (bytesRead >= 4 &&
                header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46)
            {
                return LocalArchiveFormat.Pdf;
            }
        }

        string ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".cbz", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
        {
            return LocalArchiveFormat.Zip;
        }

        if (string.Equals(ext, ".cbr", StringComparison.OrdinalIgnoreCase))
        {
            return LocalArchiveFormat.Rar;
        }

        if (string.Equals(ext, ".cb7", StringComparison.OrdinalIgnoreCase))
        {
            return LocalArchiveFormat.SevenZip;
        }

        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return LocalArchiveFormat.Pdf;
        }

        return LocalArchiveFormat.Unknown;
    }

    /// <summary>
    /// Reads the naturally sorted page list and optional <c>ComicInfo.xml</c> metadata directly from the archive.
    /// </summary>
    public ArchiveInspectionResult Inspect(string archivePath, IMetadataParser? metadataParser = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

        return DetectFormat(archivePath) switch
        {
            LocalArchiveFormat.Zip => InspectZip(archivePath, metadataParser),
            LocalArchiveFormat.Rar => InspectSharpCompress(archivePath, LocalArchiveFormat.Rar, metadataParser),
            LocalArchiveFormat.SevenZip => InspectSharpCompress(archivePath, LocalArchiveFormat.SevenZip, metadataParser),
            LocalArchiveFormat.Pdf => new ArchiveInspectionResult(
                PdfDocumentReader.InspectPages(archivePath, _securityOptions),
                Metadata: null),
            _ => throw new InvalidDataException($"Unsupported or unrecognized archive format: '{archivePath}'.")
        };
    }

    /// <summary>
    /// Opens a deterministically disposable, size-bounded stream for a single entry inside the archive.
    /// </summary>
    public Stream OpenEntryStream(string archivePath, string normalizedEntryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        string expectedPath = ArchiveSecurityGuard.ValidateEntryPath(normalizedEntryPath);

        return DetectFormat(archivePath) switch
        {
            LocalArchiveFormat.Zip => OpenZipEntryStream(archivePath, expectedPath),
            LocalArchiveFormat.Rar => OpenSharpCompressEntryStream(archivePath, LocalArchiveFormat.Rar, expectedPath),
            LocalArchiveFormat.SevenZip => OpenSharpCompressEntryStream(archivePath, LocalArchiveFormat.SevenZip, expectedPath),
            _ => throw new InvalidDataException($"Unsupported archive format for entry stream: '{archivePath}'.")
        };
    }

    /// <summary>
    /// Creates a sequential, RAM-bounded extraction session when <paramref name="archivePath"/> is a
    /// solid <c>.cbr</c>/<c>.cb7</c> archive (or returns <see langword="null"/> when random entry access is already fast).
    /// </summary>
    public SolidArchiveSession? TryCreateSolidSession(string archivePath, long maxCacheBytes)
    {
        LocalArchiveFormat format = DetectFormat(archivePath);
        if (format is not (LocalArchiveFormat.Rar or LocalArchiveFormat.SevenZip))
        {
            return null;
        }

        // 7-Zip archives are frequently solid (and even multi-block 7z benefits from sequential extraction);
        // RAR archives expose IsSolid directly.
        using IArchive probe = OpenSharpCompressArchive(archivePath, format);
        if (!probe.IsSolid && format != LocalArchiveFormat.SevenZip)
        {
            return null;
        }

        return new SolidArchiveSession(archivePath, format, _securityOptions, maxCacheBytes);
    }

    private ArchiveInspectionResult InspectZip(string archivePath, IMetadataParser? metadataParser)
    {
        using var fileStream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false);

        ArchiveSecurityGuard.ValidateEntryCount(archive.Entries.Count, _securityOptions);

        var rawPages = new List<(string NormalizedPath, long Length)>();
        ZipArchiveEntry? comicInfoEntry = null;
        int comicInfoDepth = int.MaxValue;

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string normalizedPath = ArchiveSecurityGuard.ValidateEntryPath(entry.FullName);
            if (normalizedPath.EndsWith('/') || ArchiveSecurityGuard.IsIgnoredMetadataEntry(normalizedPath))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(normalizedPath), "ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
            {
                int depth = normalizedPath.Count(static c => c == '/');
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

        List<PageEntry> pages = BuildSortedPages(rawPages);

        ComicInfoMetadata? metadata = null;
        if (comicInfoEntry is not null && metadataParser is not null)
        {
            ArchiveSecurityGuard.ValidateEntrySize(
                comicInfoEntry,
                _securityOptions.MaxMetadataUncompressedBytes,
                _securityOptions);

            using Stream entryStream = comicInfoEntry.Open();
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

    private ArchiveInspectionResult InspectSharpCompress(
        string archivePath,
        LocalArchiveFormat format,
        IMetadataParser? metadataParser)
    {
        using IArchive archive = OpenSharpCompressArchive(archivePath, format);

        var rawPages = new List<(string NormalizedPath, long Length)>();
        IArchiveEntry? comicInfoEntry = null;
        int comicInfoDepth = int.MaxValue;
        int entryCount = 0;
        bool isSolid = archive.IsSolid;

        foreach (IArchiveEntry entry in archive.Entries)
        {
            entryCount++;
            ArchiveSecurityGuard.ValidateEntryCount(entryCount, _securityOptions);

            if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            string normalizedPath = ArchiveSecurityGuard.ValidateEntryPath(entry.Key);
            if (normalizedPath.EndsWith('/') || ArchiveSecurityGuard.IsIgnoredMetadataEntry(normalizedPath))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(normalizedPath), "ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
            {
                int depth = normalizedPath.Count(static c => c == '/');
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

            ValidateSharpCompressEntrySize(entry, isSolid, _securityOptions.MaxEntryUncompressedBytes, _securityOptions);
            rawPages.Add((normalizedPath, entry.Size));
        }

        List<PageEntry> pages = BuildSortedPages(rawPages);

        ComicInfoMetadata? metadata = null;
        if (comicInfoEntry is not null && metadataParser is not null)
        {
            ValidateSharpCompressEntrySize(comicInfoEntry, isSolid, _securityOptions.MaxMetadataUncompressedBytes, _securityOptions);

            using Stream entryStream = comicInfoEntry.OpenEntryStream();
            using var bounded = new BoundedReadStream(
                entryStream,
                _securityOptions.MaxMetadataUncompressedBytes,
                comicInfoEntry.Key ?? "ComicInfo.xml");

            using var memory = new MemoryStream();
            bounded.CopyTo(memory);
            memory.Position = 0;
            metadata = metadataParser.Parse(memory);
        }

        return new ArchiveInspectionResult(pages, metadata);
    }

    private Stream OpenZipEntryStream(string archivePath, string expectedPath)
    {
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
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string currentNormalized = ArchiveSecurityGuard.ValidateEntryPath(entry.FullName);
                if (string.Equals(currentNormalized, expectedPath, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match is null)
            {
                throw new FileNotFoundException(
                    $"Page entry '{expectedPath}' was not found in archive '{archivePath}'.",
                    expectedPath);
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

    private Stream OpenSharpCompressEntryStream(string archivePath, LocalArchiveFormat format, string expectedPath)
    {
        IArchive? archive = null;
        Stream? rawStream = null;
        try
        {
            archive = OpenSharpCompressArchive(archivePath, format);
            bool isSolid = archive.IsSolid;

            IArchiveEntry? match = null;
            int entryCount = 0;
            foreach (IArchiveEntry entry in archive.Entries)
            {
                entryCount++;
                ArchiveSecurityGuard.ValidateEntryCount(entryCount, _securityOptions);

                if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
                {
                    continue;
                }

                string currentNormalized = ArchiveSecurityGuard.ValidateEntryPath(entry.Key);
                if (string.Equals(currentNormalized, expectedPath, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match is null)
            {
                throw new FileNotFoundException(
                    $"Page entry '{expectedPath}' was not found in archive '{archivePath}'.",
                    expectedPath);
            }

            ValidateSharpCompressEntrySize(match, isSolid, _securityOptions.MaxEntryUncompressedBytes, _securityOptions);
            rawStream = match.OpenEntryStream();
            return new BoundedReadStream(rawStream, _securityOptions.MaxEntryUncompressedBytes, match.Key ?? expectedPath, archive);
        }
        catch
        {
            rawStream?.Dispose();
            archive?.Dispose();
            throw;
        }
    }

    internal static IArchive OpenSharpCompressArchive(string archivePath, LocalArchiveFormat format) =>
        format switch
        {
            LocalArchiveFormat.Rar => RarArchive.OpenArchive(archivePath),
            LocalArchiveFormat.SevenZip => SevenZipArchive.OpenArchive(archivePath),
            _ => throw new InvalidDataException($"Unsupported SharpCompress archive format: {format}.")
        };

    internal static void ValidateSharpCompressEntrySize(
        IArchiveEntry entry,
        bool isSolid,
        long maxUncompressedBytes,
        ArchiveSecurityOptions options)
    {
        long size = entry.Size;
        long compressedSize = entry.CompressedSize;
        string name = entry.Key ?? string.Empty;

        if (size < 0 || compressedSize < 0)
        {
            throw new ArchiveSecurityException($"Archive entry '{name}' reports invalid negative size metadata.");
        }

        if (size > maxUncompressedBytes)
        {
            throw new ArchiveSecurityException(
                $"Archive entry '{name}' exceeds maximum allowed uncompressed size ({size} > {maxUncompressedBytes} bytes).");
        }

        // Solid 7-Zip/RAR entries often report 0 per-entry compressed size because compression spans the block;
        // actual decompressed byte counts are still strictly bounded by BoundedReadStream on read.
        if (isSolid && compressedSize == 0)
        {
            return;
        }

        ArchiveSecurityGuard.ValidateEntrySize(name, size, compressedSize, maxUncompressedBytes, options);
    }

    private static List<PageEntry> BuildSortedPages(List<(string NormalizedPath, long Length)> rawPages)
    {
        rawPages.Sort(static (a, b) =>
            NaturalStringComparer.OrdinalIgnoreCase.Compare(a.NormalizedPath, b.NormalizedPath));

        var pages = new List<PageEntry>(rawPages.Count);
        for (int i = 0; i < rawPages.Count; i++)
        {
            (string path, long length) = rawPages[i];
            pages.Add(new PageEntry(i, Path.GetFileName(path), path, length));
        }

        return pages;
    }
}

/// <summary>
/// RAM-bounded sequential extraction session for solid <c>.cb7</c>/<c>.cbr</c> archives.
/// Advances a single <see cref="IReader"/> forward on demand and retains recently extracted entries
/// within a configured memory budget so sequential reading avoids re-decompressing from entry 0.
/// </summary>
public sealed class SolidArchiveSession : IDisposable
{
    private readonly string _archivePath;
    private readonly LocalArchiveFormat _format;
    private readonly ArchiveSecurityOptions _securityOptions;
    private readonly long _maxCacheBytes;
    private readonly Lock _gate = new();

    private readonly Dictionary<string, LinkedListNode<CachedEntry>> _cacheMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CachedEntry> _lru = new();
    private long _cachedBytes;

    private IArchive? _archive;
    private IReader? _reader;
    private bool _readerExhausted;
    private bool _disposed;

    internal SolidArchiveSession(
        string archivePath,
        LocalArchiveFormat format,
        ArchiveSecurityOptions securityOptions,
        long maxCacheBytes)
    {
        _archivePath = archivePath;
        _format = format;
        _securityOptions = securityOptions;
        _maxCacheBytes = Math.Max(16L * 1024 * 1024, maxCacheBytes);
    }

    internal void StoreEntryForTests(string normalizedEntryPath, byte[] data)
    {
        lock (_gate)
        {
            StoreInCache(normalizedEntryPath, data);
        }
    }

    /// <summary>
    /// Attempts to retrieve an already-cached entry stream without advancing or resetting the sequential reader.
    /// </summary>
    public bool TryGetCachedEntryStream(string normalizedEntryPath, out Stream? stream)
    {
        stream = null;
        string expectedPath = ArchiveSecurityGuard.ValidateEntryPath(normalizedEntryPath);

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (TryGetCached(expectedPath, out byte[]? cached) && cached is not null)
            {
                stream = new MemoryStream(cached, writable: false);
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Extracts or retrieves the requested entry bytes, advancing the sequential reader forward on demand.
    /// </summary>
    public Stream OpenEntryStream(string normalizedEntryPath, CancellationToken cancellationToken = default)
    {
        string expectedPath = ArchiveSecurityGuard.ValidateEntryPath(normalizedEntryPath);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            if (TryGetCached(expectedPath, out byte[]? cached))
            {
                return new MemoryStream(cached!, writable: false);
            }

            // Advance the active sequential reader forward looking for the requested entry.
            byte[]? found = AdvanceReaderUntil(expectedPath, cancellationToken);
            if (found is not null)
            {
                return new MemoryStream(found, writable: false);
            }

            // User jumped backwards to an already-passed evicted entry: restart sequential stream once.
            ResetSequentialReader();
            found = AdvanceReaderUntil(expectedPath, cancellationToken);
            if (found is not null)
            {
                return new MemoryStream(found, writable: false);
            }

            throw new FileNotFoundException(
                $"Page entry '{expectedPath}' was not found in solid archive '{_archivePath}'.",
                expectedPath);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ResetSequentialReader();
            _cacheMap.Clear();
            _lru.Clear();
            _cachedBytes = 0;
        }
    }

    private byte[]? AdvanceReaderUntil(string expectedPath, CancellationToken cancellationToken)
    {
        EnsureSequentialReaderOpen();
        if (_reader is null || _readerExhausted)
        {
            return null;
        }

        while (_reader.MoveToNextEntry())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_reader.Entry.IsDirectory || string.IsNullOrWhiteSpace(_reader.Entry.Key))
            {
                continue;
            }

            string normalized = ArchiveSecurityGuard.ValidateEntryPath(_reader.Entry.Key);
            if (normalized.EndsWith('/') || ArchiveSecurityGuard.IsIgnoredMetadataEntry(normalized))
            {
                continue;
            }

            if (!LocalArchiveReader.IsSupportedImage(normalized))
            {
                continue;
            }

            if (_reader.Entry.Size > _securityOptions.MaxEntryUncompressedBytes)
            {
                throw new ArchiveSecurityException(
                    $"Archive entry '{normalized}' exceeds maximum allowed uncompressed size.");
            }

            byte[] bytes = ReadBoundedEntryBytes(_reader, normalized);
            StoreInCache(normalized, bytes);

            if (string.Equals(normalized, expectedPath, StringComparison.OrdinalIgnoreCase))
            {
                return bytes;
            }
        }

        _readerExhausted = true;
        return null;
    }

    private byte[] ReadBoundedEntryBytes(IReader reader, string entryName)
    {
        using Stream entryStream = reader.OpenEntryStream();
        using var bounded = new BoundedReadStream(entryStream, _securityOptions.MaxEntryUncompressedBytes, entryName);
        using var memory = reader.Entry.Size is > 0 and <= 32 * 1024 * 1024
            ? new MemoryStream((int)reader.Entry.Size)
            : new MemoryStream();
        bounded.CopyTo(memory);
        return memory.ToArray();
    }

    private void EnsureSequentialReaderOpen()
    {
        if (_reader is not null)
        {
            return;
        }

        _archive = LocalArchiveReader.OpenSharpCompressArchive(_archivePath, _format);
        _reader = _archive.ExtractAllEntries();
        _readerExhausted = false;
    }

    private void ResetSequentialReader()
    {
        _reader?.Dispose();
        _reader = null;
        _archive?.Dispose();
        _archive = null;
        _readerExhausted = false;
    }

    private bool TryGetCached(string key, out byte[]? data)
    {
        if (_cacheMap.TryGetValue(key, out LinkedListNode<CachedEntry>? node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            data = node.Value.Data;
            return true;
        }

        data = null;
        return false;
    }

    private void StoreInCache(string key, byte[] data)
    {
        if (_cacheMap.TryGetValue(key, out LinkedListNode<CachedEntry>? existing))
        {
            _cachedBytes -= existing.Value.Data.Length;
            _lru.Remove(existing);
            _cacheMap.Remove(key);
        }

        // Evict least-recently-used entries until the new entry fits inside the RAM budget.
        while (_lru.Last is not null && (_cachedBytes + data.Length) > _maxCacheBytes)
        {
            LinkedListNode<CachedEntry> oldest = _lru.Last;
            _lru.RemoveLast();
            _cacheMap.Remove(oldest.Value.Key);
            _cachedBytes -= oldest.Value.Data.Length;
        }

        if (data.Length <= _maxCacheBytes)
        {
            var node = new LinkedListNode<CachedEntry>(new CachedEntry(key, data));
            _lru.AddFirst(node);
            _cacheMap[key] = node;
            _cachedBytes += data.Length;
        }
    }

    private readonly record struct CachedEntry(string Key, byte[] Data);
}

/// <summary>
/// Holds the page list and optional <c>ComicInfo.xml</c> metadata discovered while inspecting an archive.
/// </summary>
public sealed record ArchiveInspectionResult(
    IReadOnlyList<PageEntry> Pages,
    ComicInfoMetadata? Metadata);
