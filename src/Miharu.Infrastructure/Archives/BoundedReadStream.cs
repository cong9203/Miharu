namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Wraps a readable stream and throws <see cref="ArchiveSecurityException"/> if the actual number of
/// decompressed bytes read exceeds the configured ceiling, defending against spoofed ZIP headers.
/// </summary>
public sealed class BoundedReadStream : Stream
{
    private readonly Stream _inner;
    private readonly IDisposable? _owner;
    private readonly long _maxBytes;
    private readonly string _entryName;
    private long _bytesRead;
    private bool _disposed;

    public BoundedReadStream(Stream inner, long maxBytes, string entryName, IDisposable? owner = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);

        _inner = inner;
        _maxBytes = maxBytes;
        _entryName = entryName;
        _owner = owner;
    }

    public override bool CanRead => !_disposed && _inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _bytesRead;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var read = _inner.Read(buffer, offset, count);
        AccountBytes(read);
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var read = _inner.Read(buffer);
        AccountBytes(read);
        return read;
    }

    public override int ReadByte()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var value = _inner.ReadByte();
        if (value >= 0)
        {
            AccountBytes(1);
        }

        return value;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var read = await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
        AccountBytes(read);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        AccountBytes(read);
        return read;
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _inner.Dispose();
            _owner?.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            await _inner.DisposeAsync().ConfigureAwait(false);
            if (_owner is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                _owner?.Dispose();
            }
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    private void AccountBytes(int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (count > _maxBytes - _bytesRead)
        {
            throw new ArchiveSecurityException(
                $"Actual decompressed stream for '{_entryName}' exceeded the maximum allowed size of {_maxBytes} bytes.");
        }

        _bytesRead += count;
    }
}
