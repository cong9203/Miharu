using SkiaSharp;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Detects near-white uniform page borders off the UI thread directly on a decoded <see cref="SKBitmap"/>
/// (zero bitmap copy) so <c>ReaderCanvas</c> can crop margins purely via GPU source-rect sampling.
/// </summary>
public static class WhiteMarginCropDetector
{
    private const byte WhiteThreshold = 242;
    private const byte AlphaThreshold = 16;
    private const double InkRatioThreshold = 0.005;
    private const double MinContentFraction = 0.05;
    private const double MinMeaningfulTrimFraction = 0.02;

    /// <summary>
    /// Computes a safe content bounding box (<see cref="SKRect"/>) inside <paramref name="bitmap"/>,
    /// falling back to the full uncropped bounds on all-white, tiny, or borderless pages.
    /// </summary>
    public static unsafe SKRect DetectContentRect(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        int width = bitmap.Width;
        int height = bitmap.Height;
        var fullRect = new SKRect(0, 0, width, height);

        if (width < 16 || height < 16)
        {
            return fullRect;
        }

        IntPtr pixelsPtr = bitmap.GetPixels();
        bool fastPath = pixelsPtr != IntPtr.Zero
            && bitmap.BytesPerPixel == 4
            && bitmap.ColorType is SKColorType.Rgba8888 or SKColorType.Bgra8888;

        int rowBytes = bitmap.RowBytes;
        byte* basePtr = fastPath ? (byte*)pixelsPtr : null;

        int sampleStepX = Math.Max(1, width / 600);
        int sampleStepY = Math.Max(1, height / 600);

        int sampledColumns = Math.Max(1, (width + sampleStepX - 1) / sampleStepX);
        int sampledRows = Math.Max(1, (height + sampleStepY - 1) / sampleStepY);
        int minRowInkPixels = Math.Max(2, (int)Math.Ceiling(sampledColumns * InkRatioThreshold));
        int minColInkPixels = Math.Max(2, (int)Math.Ceiling(sampledRows * InkRatioThreshold));

        int top = FindTop(bitmap, basePtr, rowBytes, width, height, sampleStepX, minRowInkPixels);
        if (top < 0)
        {
            // Entire page is near-white -> fall back cleanly to full image.
            return fullRect;
        }

        int bottom = FindBottom(bitmap, basePtr, rowBytes, width, height, top, sampleStepX, minRowInkPixels);
        if (bottom < top)
        {
            return fullRect;
        }

        int left = FindLeft(bitmap, basePtr, rowBytes, width, top, bottom, sampleStepY, minColInkPixels);
        if (left < 0)
        {
            return fullRect;
        }

        int right = FindRight(bitmap, basePtr, rowBytes, width, left, top, bottom, sampleStepY, minColInkPixels);
        if (right < left)
        {
            return fullRect;
        }

        int contentWidth = right - left + 1;
        int contentHeight = bottom - top + 1;

        if (contentWidth < width * MinContentFraction || contentHeight < height * MinContentFraction)
        {
            return fullRect;
        }

        // Apply safe breathing margin so outer panel lines are never clipped.
        int padX = Math.Clamp((int)Math.Round(width * 0.006), 4, 12);
        int padY = Math.Clamp((int)Math.Round(height * 0.006), 4, 12);

        int croppedLeft = Math.Max(0, left - padX);
        int croppedTop = Math.Max(0, top - padY);
        int croppedRight = Math.Min(width, right + 1 + padX);
        int croppedBottom = Math.Min(height, bottom + 1 + padY);

        double trimLeftFrac = (double)croppedLeft / width;
        double trimRightFrac = (double)(width - croppedRight) / width;
        double trimTopFrac = (double)croppedTop / height;
        double trimBottomFrac = (double)(height - croppedBottom) / height;

        if (trimLeftFrac < MinMeaningfulTrimFraction &&
            trimRightFrac < MinMeaningfulTrimFraction &&
            trimTopFrac < MinMeaningfulTrimFraction &&
            trimBottomFrac < MinMeaningfulTrimFraction)
        {
            return fullRect;
        }

        return new SKRect(croppedLeft, croppedTop, croppedRight, croppedBottom);
    }

    private static unsafe int FindTop(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int width,
        int height,
        int stepX,
        int minInk)
    {
        for (int y = 0; y < height; y++)
        {
            if (CountRowInk(bitmap, basePtr, rowBytes, width, y, stepX, minInk) >= minInk)
            {
                return y;
            }
        }

        return -1;
    }

    private static unsafe int FindBottom(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int width,
        int height,
        int top,
        int stepX,
        int minInk)
    {
        for (int y = height - 1; y >= top; y--)
        {
            if (CountRowInk(bitmap, basePtr, rowBytes, width, y, stepX, minInk) >= minInk)
            {
                return y;
            }
        }

        return -1;
    }

    private static unsafe int FindLeft(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int width,
        int top,
        int bottom,
        int stepY,
        int minInk)
    {
        for (int x = 0; x < width; x++)
        {
            if (CountColumnInk(bitmap, basePtr, rowBytes, x, top, bottom, stepY, minInk) >= minInk)
            {
                return x;
            }
        }

        return -1;
    }

    private static unsafe int FindRight(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int width,
        int left,
        int top,
        int bottom,
        int stepY,
        int minInk)
    {
        for (int x = width - 1; x >= left; x--)
        {
            if (CountColumnInk(bitmap, basePtr, rowBytes, x, top, bottom, stepY, minInk) >= minInk)
            {
                return x;
            }
        }

        return -1;
    }

    private static unsafe int CountRowInk(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int width,
        int y,
        int stepX,
        int stopAt)
    {
        int ink = 0;
        if (basePtr != null)
        {
            byte* row = basePtr + (y * rowBytes);
            for (int x = 0; x < width; x += stepX)
            {
                byte* px = row + (x * 4);
                if (IsInkPixel(px[0], px[1], px[2], px[3]))
                {
                    if (++ink >= stopAt)
                    {
                        return ink;
                    }
                }
            }

            return ink;
        }

        for (int x = 0; x < width; x += stepX)
        {
            SKColor c = bitmap.GetPixel(x, y);
            if (IsInkPixel(c.Red, c.Green, c.Blue, c.Alpha))
            {
                if (++ink >= stopAt)
                {
                    return ink;
                }
            }
        }

        return ink;
    }

    private static unsafe int CountColumnInk(
        SKBitmap bitmap,
        byte* basePtr,
        int rowBytes,
        int x,
        int top,
        int bottom,
        int stepY,
        int stopAt)
    {
        int ink = 0;
        if (basePtr != null)
        {
            int xOffset = x * 4;
            for (int y = top; y <= bottom; y += stepY)
            {
                byte* px = basePtr + (y * rowBytes) + xOffset;
                if (IsInkPixel(px[0], px[1], px[2], px[3]))
                {
                    if (++ink >= stopAt)
                    {
                        return ink;
                    }
                }
            }

            return ink;
        }

        for (int y = top; y <= bottom; y += stepY)
        {
            SKColor c = bitmap.GetPixel(x, y);
            if (IsInkPixel(c.Red, c.Green, c.Blue, c.Alpha))
            {
                if (++ink >= stopAt)
                {
                    return ink;
                }
            }
        }

        return ink;
    }

    private static bool IsInkPixel(byte c0, byte c1, byte c2, byte alpha) =>
        alpha >= AlphaThreshold && (c0 < WhiteThreshold || c1 < WhiteThreshold || c2 < WhiteThreshold);
}
