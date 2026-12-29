using Miharu.Core.Models;
using SkiaSharp;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Optional infrastructure fast path for page providers (such as PDFium) that render directly
/// into an <see cref="SKBitmap"/> pixel buffer, eliminating intermediate PNG/WebP re-encoding.
/// </summary>
public interface IDirectSkiaPageProvider
{
    /// <summary>
    /// Renders <paramref name="page"/> directly into a new <see cref="SKBitmap"/> scaled cleanly
    /// within optional <paramref name="maxWidth"/> and <paramref name="maxHeight"/> bounds.
    /// Caller owns and must dispose the returned bitmap.
    /// </summary>
    Task<SKBitmap> RenderPageBitmapAsync(
        PageEntry page,
        int? maxWidth = null,
        int? maxHeight = null,
        CancellationToken cancellationToken = default);
}
