using SkiaSharp;

namespace Miharu.Desktop.Reader;

/// <summary>
/// Deterministically disposable wrapper around an immutable <see cref="SKImage"/> stored inside
/// <c>Miharu.ReadingEngine</c>'s ref-counted LRU cache.
/// </summary>
public sealed class DecodedPage : IDisposable
{
    private SKImage? _image;

    public DecodedPage(SKImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        _image = image;
        Width = image.Width;
        Height = image.Height;
        EstimatedSizeBytes = Math.Max(1L, (long)Width * Height * 4L);
    }

    public int Width { get; }

    public int Height { get; }

    public long EstimatedSizeBytes { get; }

    public SKImage Image
    {
        get
        {
            SKImage? image = Volatile.Read(ref _image);
            ObjectDisposedException.ThrowIf(image is null, this);
            return image;
        }
    }

    public void Dispose()
    {
        SKImage? image = Interlocked.Exchange(ref _image, null);
        image?.Dispose();
    }
}
