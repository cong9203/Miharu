namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Configuration options for continuous vertical (webtoon) layout and texture tiling.
/// </summary>
public sealed record WebtoonLayoutOptions
{
    /// <summary>
    /// Default maximum height in pixels per GPU texture slice.
    /// </summary>
    public const int DefaultMaxTextureHeight = 4096;

    /// <summary>
    /// Default height-to-width ratio assumed for pages whose dimensions are not yet known.
    /// </summary>
    public const double DefaultPlaceholderAspectRatioValue = 1.45;

    /// <summary>
    /// Gets the default webtoon layout options instance.
    /// </summary>
    public static WebtoonLayoutOptions Default { get; } = new();

    /// <summary>
    /// Gets the vertical spacing in display units between consecutive pages.
    /// </summary>
    public double PageSpacing { get; init; }

    /// <summary>
    /// Gets the fallback height-to-width ratio used when a page's dimensions are unknown.
    /// </summary>
    public double DefaultPlaceholderAspectRatio { get; init; } = DefaultPlaceholderAspectRatioValue;

    /// <summary>
    /// Gets the maximum source height in pixels allowed per rendered tile slice.
    /// </summary>
    public int MaxTextureHeight { get; init; } = DefaultMaxTextureHeight;

    internal void Validate()
    {
        if (!double.IsFinite(PageSpacing) || PageSpacing < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(PageSpacing), PageSpacing, "Page spacing must be finite and non-negative.");
        }

        if (!double.IsFinite(DefaultPlaceholderAspectRatio) || DefaultPlaceholderAspectRatio <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(DefaultPlaceholderAspectRatio),
                DefaultPlaceholderAspectRatio,
                "Default placeholder aspect ratio must be a finite positive number.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTextureHeight);
    }
}

/// <summary>
/// Describes a vertical slice of a tall image so each slice stays within GPU texture height limits.
/// </summary>
public readonly record struct ImageTileSlice(
    int TileIndex,
    int SourceY,
    int SourceHeight,
    double DisplayOffsetY,
    double DisplayHeight);

/// <summary>
/// Computed vertical placement and optional tile slices for a single webtoon page.
/// </summary>
public sealed record WebtoonPageMetrics(
    int PageIndex,
    double TopY,
    double Height,
    double Width,
    IReadOnlyList<ImageTileSlice> Tiles)
{
    /// <summary>
    /// Gets the bottom Y coordinate of this page in vertical scroll space.
    /// </summary>
    public double BottomY => TopY + Height;
}

/// <summary>
/// Computed vertical layout metrics for all pages in a webtoon chapter.
/// </summary>
public sealed record WebtoonLayoutMetrics(
    double ViewportWidth,
    double TotalHeight,
    IReadOnlyList<WebtoonPageMetrics> Pages);

/// <summary>
/// Identifies the visible and buffered page index ranges for a webtoon viewport.
/// </summary>
public readonly record struct WebtoonViewportRange(
    int FirstVisiblePageIndex,
    int LastVisiblePageIndex,
    int FirstBufferedPageIndex,
    int LastBufferedPageIndex,
    int AnchorPageIndex)
{
    /// <summary>
    /// Gets an empty viewport range representing a chapter with no pages.
    /// </summary>
    public static WebtoonViewportRange Empty { get; } = new(-1, -1, -1, -1, -1);

    /// <summary>
    /// Gets a value indicating whether at least one page index is covered by this range.
    /// </summary>
    public bool HasVisiblePages => FirstVisiblePageIndex >= 0;
}

/// <summary>
/// Calculates vertical stacking coordinates, viewport windowing, and GPU-safe tile slices for webtoon mode.
/// </summary>
public static class WebtoonLayoutCalculator
{
    /// <summary>
    /// Splits an image of height <paramref name="sourceHeight"/> into contiguous vertical slices not exceeding <paramref name="maxTextureHeight"/>.
    /// </summary>
    public static IReadOnlyList<ImageTileSlice> CalculateTiles(
        int sourceHeight,
        int maxTextureHeight = WebtoonLayoutOptions.DefaultMaxTextureHeight,
        double displayScale = 1.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTextureHeight);

        if (!double.IsFinite(displayScale) || displayScale <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(displayScale), displayScale, "Display scale must be a finite positive number.");
        }

        if (sourceHeight == 0)
        {
            return [];
        }

        if (sourceHeight <= maxTextureHeight)
        {
            return [new ImageTileSlice(0, 0, sourceHeight, 0d, sourceHeight * displayScale)];
        }

        var tileCount = (int)Math.Ceiling((double)sourceHeight / maxTextureHeight);
        var tiles = new ImageTileSlice[tileCount];
        var sourceY = 0;

        for (var i = 0; i < tileCount; i++)
        {
            var sliceHeight = Math.Min(maxTextureHeight, sourceHeight - sourceY);
            tiles[i] = new ImageTileSlice(
                TileIndex: i,
                SourceY: sourceY,
                SourceHeight: sliceHeight,
                DisplayOffsetY: sourceY * displayScale,
                DisplayHeight: sliceHeight * displayScale);
            sourceY += sliceHeight;
        }

        return tiles;
    }

    /// <summary>
    /// Computes stacked vertical metrics and tile slices for all pages scaled to <paramref name="viewportWidth"/>.
    /// </summary>
    public static WebtoonLayoutMetrics BuildMetrics(
        IReadOnlyList<PageDimensions> pages,
        double viewportWidth,
        WebtoonLayoutOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pages);

        if (!double.IsFinite(viewportWidth) || viewportWidth < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(viewportWidth), viewportWidth, "Viewport width must be finite and non-negative.");
        }

        var effectiveOptions = options ?? WebtoonLayoutOptions.Default;
        effectiveOptions.Validate();

        if (pages.Count == 0)
        {
            return new WebtoonLayoutMetrics(viewportWidth, 0d, []);
        }

        var metrics = new WebtoonPageMetrics[pages.Count];
        var cursorY = 0d;

        for (var i = 0; i < pages.Count; i++)
        {
            var dims = pages[i];
            double displayHeight;
            IReadOnlyList<ImageTileSlice> tiles;

            if (dims.IsKnown && viewportWidth > 0d)
            {
                var scale = viewportWidth / dims.Width;
                displayHeight = dims.Height * scale;
                tiles = CalculateTiles(dims.Height, effectiveOptions.MaxTextureHeight, scale);
            }
            else if (dims.IsKnown)
            {
                displayHeight = 0d;
                tiles = [];
            }
            else
            {
                displayHeight = viewportWidth * effectiveOptions.DefaultPlaceholderAspectRatio;
                tiles = [];
            }

            metrics[i] = new WebtoonPageMetrics(
                PageIndex: i,
                TopY: cursorY,
                Height: displayHeight,
                Width: viewportWidth,
                Tiles: tiles);

            cursorY += displayHeight;
            if (i < pages.Count - 1)
            {
                cursorY += effectiveOptions.PageSpacing;
            }
        }

        return new WebtoonLayoutMetrics(viewportWidth, cursorY, metrics);
    }

    /// <summary>
    /// Determines the visible and buffered page index ranges for the given vertical scroll offset and viewport height using O(log N) binary search.
    /// </summary>
    public static WebtoonViewportRange GetVisibleRange(
        WebtoonLayoutMetrics metrics,
        double scrollOffsetY,
        double viewportHeight,
        double bufferPixels = 0d)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        if (!double.IsFinite(scrollOffsetY))
        {
            throw new ArgumentOutOfRangeException(nameof(scrollOffsetY), scrollOffsetY, "Scroll offset must be finite.");
        }

        if (!double.IsFinite(viewportHeight) || viewportHeight < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(viewportHeight), viewportHeight, "Viewport height must be finite and non-negative.");
        }

        if (!double.IsFinite(bufferPixels) || bufferPixels < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferPixels), bufferPixels, "Buffer pixels must be finite and non-negative.");
        }

        var pages = metrics.Pages;
        if (pages.Count == 0)
        {
            return WebtoonViewportRange.Empty;
        }

        var visibleTop = Math.Max(0d, scrollOffsetY);
        var visibleBottom = Math.Max(visibleTop, scrollOffsetY + viewportHeight);
        var (firstVisible, lastVisible) = FindIntersectingRange(pages, visibleTop, visibleBottom);

        var bufferedTop = Math.Max(0d, visibleTop - bufferPixels);
        var bufferedBottom = visibleBottom + bufferPixels;
        var (firstBuffered, lastBuffered) = FindIntersectingRange(pages, bufferedTop, bufferedBottom);

        firstBuffered = Math.Min(firstBuffered, firstVisible);
        lastBuffered = Math.Max(lastBuffered, lastVisible);

        var anchor = FindAnchorPage(pages, visibleTop, firstVisible);

        return new WebtoonViewportRange(
            FirstVisiblePageIndex: firstVisible,
            LastVisiblePageIndex: lastVisible,
            FirstBufferedPageIndex: firstBuffered,
            LastBufferedPageIndex: lastBuffered,
            AnchorPageIndex: anchor);
    }

    private static (int First, int Last) FindIntersectingRange(
        IReadOnlyList<WebtoonPageMetrics> pages,
        double rangeTop,
        double rangeBottom)
    {
        var count = pages.Count;
        if (rangeTop >= pages[count - 1].BottomY)
        {
            return (count - 1, count - 1);
        }

        if (rangeBottom <= pages[0].TopY)
        {
            return (0, 0);
        }

        var first = FindFirstWithBottomGreaterThan(pages, rangeTop);
        var last = FindLastWithTopLessThan(pages, rangeBottom == rangeTop ? rangeTop + double.Epsilon : rangeBottom);

        if (first > last)
        {
            // Range falls strictly inside inter-page spacing; snap to whichever adjacent page is closer to range midpoint.
            var midpoint = rangeTop + ((rangeBottom - rangeTop) * 0.5);
            var upperIndex = Math.Clamp(first, 0, count - 1);
            var lowerIndex = Math.Clamp(last, 0, count - 1);
            var distToLower = Math.Abs(midpoint - pages[lowerIndex].BottomY);
            var distToUpper = Math.Abs(pages[upperIndex].TopY - midpoint);
            var nearest = distToLower <= distToUpper ? lowerIndex : upperIndex;
            return (nearest, nearest);
        }

        return (first, last);
    }

    private static int FindFirstWithBottomGreaterThan(IReadOnlyList<WebtoonPageMetrics> pages, double y)
    {
        var low = 0;
        var high = pages.Count - 1;
        var result = pages.Count - 1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (pages[mid].BottomY > y)
            {
                result = mid;
                high = mid - 1;
            }
            else
            {
                low = mid + 1;
            }
        }

        return result;
    }

    private static int FindLastWithTopLessThan(IReadOnlyList<WebtoonPageMetrics> pages, double y)
    {
        var low = 0;
        var high = pages.Count - 1;
        var result = 0;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (pages[mid].TopY < y)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private static int FindAnchorPage(IReadOnlyList<WebtoonPageMetrics> pages, double visibleTop, int fallbackIndex)
    {
        var candidate = FindFirstWithBottomGreaterThan(pages, visibleTop);
        if (visibleTop >= pages[candidate].TopY && visibleTop < pages[candidate].BottomY)
        {
            return candidate;
        }

        return fallbackIndex;
    }
}
