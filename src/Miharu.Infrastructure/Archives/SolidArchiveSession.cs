using Miharu.Core.Models;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace Miharu.Infrastructure.Archives;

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

            if (!SupportedMediaFormats.IsSupportedReaderImageFile(normalized))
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
