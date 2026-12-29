using SkiaSharp;

namespace Miharu.Desktop.Reader;

/// <summary>
/// Deterministically disposable wrapper around an immutable <see cref="SKImage"/> stored inside
/// <c>Miharu.ReadingEngine</c>'s ref-counted LRU cache, alongside an optional off-thread computed
/// white-margin content crop rectangle (<see cref="ContentCropRect"/>) applied zero-copy on the GPU.
/// </summary>
public sealed class DecodedPage : IDisposable
{
    private SKImage? _image;

    public DecodedPage(SKImage image, SKRect? contentCropRect = null)
    {
        ArgumentNullException.ThrowIfNull(image);

        _image = image;
        Width = image.Width;
        Height = image.Height;
        EstimatedSizeBytes = Math.Max(1L, (long)Width * Height * 4L);
        ContentCropRect = NormalizeCropRect(contentCropRect, Width, Height);
    }

    public int Width { get; }

    public int Height { get; }

    public long EstimatedSizeBytes { get; }

    /// <summary>
    /// Safe content bounding rectangle computed off-thread during decode for zero-copy Auto-Crop White Margins.
    /// </summary>
    public SKRect ContentCropRect { get; }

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

    private static SKRect NormalizeCropRect(SKRect? candidate, int width, int height)
    {
        var full = new SKRect(0, 0, width, height);
        if (candidate is not { } rect || width <= 0 || height <= 0)
        {
            return full;
        }

        float left = Math.Clamp(rect.Left, 0f, width - 1);
        float top = Math.Clamp(rect.Top, 0f, height - 1);
        float right = Math.Clamp(rect.Right, left + 1f, width);
        float bottom = Math.Clamp(rect.Bottom, top + 1f, height);
        return new SKRect(left, top, right, bottom);
    }
}
