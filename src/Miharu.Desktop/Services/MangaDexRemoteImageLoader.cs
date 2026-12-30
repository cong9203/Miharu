using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Miharu.Core.Abstractions;
using Miharu.Core.MangaDex;
using SkiaSharp;

namespace Miharu.Desktop.Services;

/// <summary>
/// Loads online MangaDex cover thumbnails (<c>.256.jpg</c> / <c>.512.jpg</c>) off the UI thread via
/// <see cref="IMangaDexImageClient"/> into a bounded in-memory LRU cache with request deduplication
/// and deterministic disposal.
/// </summary>
public sealed class MangaDexRemoteImageLoader : IDisposable
{
    private readonly IMangaDexImageClient _imageClient;
    private readonly IDominantColorExtractor _dominantColorExtractor;
    private readonly int _maxEntries;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly Lock _cacheGate = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> _lru = new();
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new(StringComparer.Ordinal);
    private bool _disposed;

    public MangaDexRemoteImageLoader(
        IMangaDexImageClient imageClient,
        IDominantColorExtractor dominantColorExtractor,
        int maxEntries = 160,
        int maxConcurrency = 6)
    {
        ArgumentNullException.ThrowIfNull(imageClient);
        ArgumentNullException.ThrowIfNull(dominantColorExtractor);

        _imageClient = imageClient;
        _dominantColorExtractor = dominantColorExtractor;
        _maxEntries = Math.Max(32, maxEntries);
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency));
    }

    public async Task<Bitmap?> LoadAsync(string? imageUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) || _disposed)
        {
            return null;
        }

        string key = imageUrl.Trim();
        if (TryGetCached(key, out Bitmap? cached))
        {
            return cached;
        }

        Task<Bitmap?> loadTask = _inFlight.GetOrAdd(key, static (url, state) => state.FetchAndCacheAsync(url), this);

        try
        {
            return await loadTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<(Bitmap? Bitmap, string? DominantColorHex)> LoadWithDominantColorAsync(
        string? imageUrl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) || _disposed)
        {
            return (null, null);
        }

        string key = imageUrl.Trim();
        await _concurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return (null, null);
            }

            await using Stream stream = await _imageClient.OpenImageStreamAsync(key, cancellationToken).ConfigureAwait(false);
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return (null, null);
            }

            string? dominantHex = null;
            if (stream.CanSeek)
            {
                try
                {
                    dominantHex = _dominantColorExtractor.ExtractDominantColorHex(stream);
                }
                catch
                {
                    dominantHex = null;
                }

                stream.Position = 0;
            }

            if (TryGetCached(key, out Bitmap? cached))
            {
                return (cached, dominantHex);
            }

            Bitmap bitmap = new(stream);
            InsertOrReplace(key, bitmap);
            return (bitmap, dominantHex);
        }
        catch (OperationCanceledException)
        {
            return (null, null);
        }
        catch
        {
            return (null, null);
        }
        finally
        {
            _concurrencyGate.Release();
        }
    }

    /// <summary>
    /// Decodes a high-resolution cover preview image off-thread capped to <paramref name="maxDimension"/>
    /// on the longest edge without inserting it into the thumbnail LRU cache.
    /// Caller owns and must deterministically <see cref="Bitmap.Dispose"/> the returned bitmap.
    /// </summary>
    public async Task<Bitmap?> LoadPreviewBitmapAsync(
        string? imageUrl,
        int maxDimension = 1600,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) || _disposed)
        {
            return null;
        }

        string key = imageUrl.Trim();
        int safeMax = Math.Clamp(maxDimension, 256, 2400);

        await _concurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            await using Stream networkStream = await _imageClient.OpenImageStreamAsync(key, cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await networkStream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (_disposed || cancellationToken.IsCancellationRequested || buffer.Length == 0)
            {
                return null;
            }

            buffer.Position = 0;
            int width = 0;
            int height = 0;
            using (SKCodec? codec = SKCodec.Create(buffer))
            {
                if (codec is not null)
                {
                    width = codec.Info.Width;
                    height = codec.Info.Height;
                }
            }

            buffer.Position = 0;
            if (width > safeMax || height > safeMax)
            {
                return width >= height
                    ? Bitmap.DecodeToWidth(buffer, safeMax, BitmapInterpolationMode.HighQuality)
                    : Bitmap.DecodeToHeight(buffer, safeMax, BitmapInterpolationMode.HighQuality);
            }

            return new Bitmap(buffer);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            _concurrencyGate.Release();
        }
    }

    private async Task<Bitmap?> FetchAndCacheAsync(string imageUrl)
    {
        bool entered = false;
        try
        {
            if (_disposed)
            {
                return null;
            }

            await _concurrencyGate.WaitAsync().ConfigureAwait(false);
            entered = true;

            if (_disposed)
            {
                return null;
            }

            if (TryGetCached(imageUrl, out Bitmap? cached))
            {
                return cached;
            }

            await using Stream stream = await _imageClient.OpenImageStreamAsync(imageUrl, CancellationToken.None).ConfigureAwait(false);
            if (_disposed)
            {
                return null;
            }

            Bitmap bitmap = new(stream);
            InsertOrReplace(imageUrl, bitmap);
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (entered)
            {
                _concurrencyGate.Release();
            }

            _inFlight.TryRemove(imageUrl, out _);
        }
    }

    private bool TryGetCached(string key, out Bitmap? bitmap)
    {
        lock (_cacheGate)
        {
            if (_disposed || !_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                bitmap = null;
                return false;
            }

            _lru.Remove(node);
            _lru.AddFirst(node);
            bitmap = node.Value.Bitmap;
            return true;
        }
    }

    private void InsertOrReplace(string key, Bitmap bitmap)
    {
        List<Bitmap>? toDispose = null;

        lock (_cacheGate)
        {
            if (_disposed)
            {
                bitmap.Dispose();
                return;
            }

            if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
            {
                _lru.Remove(existing);
                toDispose ??= [];
                toDispose.Add(existing.Value.Bitmap);
                existing.Value = new CacheEntry(key, bitmap);
                _lru.AddFirst(existing);
            }
            else
            {
                var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, bitmap));
                _lru.AddFirst(node);
                _map[key] = node;

                while (_map.Count > _maxEntries && _lru.Last is { } victim)
                {
                    _lru.RemoveLast();
                    _map.Remove(victim.Value.Key);
                    toDispose ??= [];
                    toDispose.Add(victim.Value.Bitmap);
                }
            }
        }

        if (toDispose is not null)
        {
            foreach (Bitmap old in toDispose)
            {
                old.Dispose();
            }
        }
    }

    public void Dispose()
    {
        List<Bitmap> toDispose;
        lock (_cacheGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toDispose = _lru.Select(static e => e.Bitmap).ToList();
            _lru.Clear();
            _map.Clear();
        }

        foreach (Bitmap bitmap in toDispose)
        {
            bitmap.Dispose();
        }

        _concurrencyGate.Dispose();
    }

    private sealed record CacheEntry(string Key, Bitmap Bitmap);
}
