using Miharu.ReadingEngine.Layout;

namespace Miharu.ReadingEngine.Tests;

public sealed class WebtoonAndViewportTests
{
    [Fact]
    public void CalculateTiles_UnderLimit_ReturnsSingleTile()
    {
        var tiles = WebtoonLayoutCalculator.CalculateTiles(sourceHeight: 2048, maxTextureHeight: 4096, displayScale: 0.5);

        var tile = Assert.Single(tiles);
        Assert.Equal(0, tile.TileIndex);
        Assert.Equal(0, tile.SourceY);
        Assert.Equal(2048, tile.SourceHeight);
        Assert.Equal(0d, tile.DisplayOffsetY);
        Assert.Equal(1024d, tile.DisplayHeight, precision: 6);
    }

    [Fact]
    public void CalculateTiles_ExactMultipleAndRemainder_ProducesContiguousSlices()
    {
        var exact = WebtoonLayoutCalculator.CalculateTiles(8192, maxTextureHeight: 4096, displayScale: 1.0);
        Assert.Equal(2, exact.Count);
        Assert.Equal(0, exact[0].SourceY);
        Assert.Equal(4096, exact[0].SourceHeight);
        Assert.Equal(4096, exact[1].SourceY);
        Assert.Equal(4096, exact[1].SourceHeight);

        var remainder = WebtoonLayoutCalculator.CalculateTiles(10000, maxTextureHeight: 4096, displayScale: 0.5);
        Assert.Equal(3, remainder.Count);
        Assert.Equal(0, remainder[0].SourceY);
        Assert.Equal(4096, remainder[0].SourceHeight);
        Assert.Equal(4096, remainder[1].SourceY);
        Assert.Equal(4096, remainder[1].SourceHeight);
        Assert.Equal(8192, remainder[2].SourceY);
        Assert.Equal(1808, remainder[2].SourceHeight);
        Assert.Equal(4096d, remainder[2].DisplayOffsetY, precision: 6);
        Assert.Equal(904d, remainder[2].DisplayHeight, precision: 6);
        Assert.Equal(10000, remainder.Sum(static t => t.SourceHeight));
    }

    [Fact]
    public void CalculateTiles_ZeroHeight_ReturnsEmpty()
    {
        Assert.Empty(WebtoonLayoutCalculator.CalculateTiles(0));
    }

    [Fact]
    public void BuildMetrics_MixedKnownAndUnknownDimensions_AppliesSpacingAndTiling()
    {
        var pages = new[]
        {
            new PageDimensions(800, 1600),
            default, // unknown dimensions -> placeholder
            new PageDimensions(800, 10000)
        };

        var options = new WebtoonLayoutOptions
        {
            PageSpacing = 20d,
            DefaultPlaceholderAspectRatio = 1.5,
            MaxTextureHeight = 4096
        };

        var metrics = WebtoonLayoutCalculator.BuildMetrics(pages, viewportWidth: 400d, options);

        Assert.Equal(3, metrics.Pages.Count);
        Assert.Equal(0d, metrics.Pages[0].TopY, precision: 6);
        Assert.Equal(800d, metrics.Pages[0].Height, precision: 6);
        Assert.Single(metrics.Pages[0].Tiles);

        Assert.Equal(820d, metrics.Pages[1].TopY, precision: 6);
        Assert.Equal(600d, metrics.Pages[1].Height, precision: 6);
        Assert.Empty(metrics.Pages[1].Tiles);

        Assert.Equal(1440d, metrics.Pages[2].TopY, precision: 6);
        Assert.Equal(5000d, metrics.Pages[2].Height, precision: 6);
        Assert.Equal(3, metrics.Pages[2].Tiles.Count);

        Assert.Equal(6440d, metrics.TotalHeight, precision: 6);
        Assert.Equal(metrics.TotalHeight, metrics.Pages[^1].BottomY, precision: 6);
    }

    [Fact]
    public void GetVisibleRange_ReturnsVisibleBufferedAndAnchorAcrossScrollPositions()
    {
        var pages = Enumerable.Repeat(new PageDimensions(500, 1000), 6).ToArray();
        var metrics = WebtoonLayoutCalculator.BuildMetrics(pages, viewportWidth: 500d, new WebtoonLayoutOptions { PageSpacing = 100d });
        // Page intervals: [0,1000], [1100,2100], [2200,3200], [3300,4300], [4400,5400], [5500,6500]

        var top = WebtoonLayoutCalculator.GetVisibleRange(metrics, scrollOffsetY: 0d, viewportHeight: 800d, bufferPixels: 500d);
        Assert.True(top.HasVisiblePages);
        Assert.Equal(0, top.FirstVisiblePageIndex);
        Assert.Equal(0, top.LastVisiblePageIndex);
        Assert.Equal(0, top.FirstBufferedPageIndex);
        Assert.Equal(1, top.LastBufferedPageIndex);
        Assert.Equal(0, top.AnchorPageIndex);

        var mid = WebtoonLayoutCalculator.GetVisibleRange(metrics, scrollOffsetY: 2300d, viewportHeight: 1200d, bufferPixels: 1000d);
        Assert.Equal(2, mid.FirstVisiblePageIndex);
        Assert.Equal(3, mid.LastVisiblePageIndex);
        Assert.Equal(1, mid.FirstBufferedPageIndex);
        Assert.Equal(4, mid.LastBufferedPageIndex);
        Assert.Equal(2, mid.AnchorPageIndex);

        var bottom = WebtoonLayoutCalculator.GetVisibleRange(metrics, scrollOffsetY: 9000d, viewportHeight: 800d, bufferPixels: 500d);
        Assert.Equal(5, bottom.FirstVisiblePageIndex);
        Assert.Equal(5, bottom.LastVisiblePageIndex);
        Assert.Equal(5, bottom.AnchorPageIndex);
    }

    [Fact]
    public void GetVisibleRange_EmptyMetrics_ReturnsEmpty()
    {
        var empty = WebtoonLayoutCalculator.BuildMetrics([], 800d);
        var range = WebtoonLayoutCalculator.GetVisibleRange(empty, 0d, 600d);

        Assert.Equal(WebtoonViewportRange.Empty, range);
        Assert.False(range.HasVisiblePages);
    }

    [Theory]
    [InlineData(FitMode.FitWidth, 1000, 2000, 800, 600, 1.0, 800, 1600, 0.8)]
    [InlineData(FitMode.FitHeight, 1000, 2000, 800, 600, 1.0, 300, 600, 0.3)]
    [InlineData(FitMode.FitPage, 1000, 2000, 800, 600, 1.0, 300, 600, 0.3)]
    [InlineData(FitMode.FitPage, 2000, 1000, 800, 600, 1.0, 800, 400, 0.4)]
    [InlineData(FitMode.Original, 1000, 2000, 800, 600, 1.0, 1000, 2000, 1.0)]
    [InlineData(FitMode.FitWidth, 1000, 2000, 800, 600, 1.5, 1200, 2400, 1.2)]
    public void CalculateFit_ComputesExpectedDimensions(
        FitMode mode,
        double contentW,
        double contentH,
        double viewportW,
        double viewportH,
        double zoom,
        double expectedW,
        double expectedH,
        double expectedScale)
    {
        var result = ViewportCalculator.CalculateFit(contentW, contentH, viewportW, viewportH, mode, zoom);

        Assert.Equal(expectedW, result.Width, precision: 6);
        Assert.Equal(expectedH, result.Height, precision: 6);
        Assert.Equal(expectedScale, result.EffectiveScale, precision: 6);
    }
}
