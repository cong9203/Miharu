using Miharu.Core.Models;
using Miharu.ReadingEngine.Layout;

namespace Miharu.ReadingEngine.Tests;

public sealed class SpreadLayoutEngineTests
{
    private static readonly PageDimensions Portrait = new(1000, 1500);
    private static readonly PageDimensions Wide = new(2000, 1400);

    [Fact]
    public void BuildLayout_EmptyChapter_ReturnsEmptyLayout()
    {
        var layout = SpreadLayoutEngine.BuildLayout(0, ReadingMode.DoublePage, ReadingDirection.RightToLeft);

        Assert.True(layout.IsEmpty);
        Assert.Equal(0, layout.TotalPages);
        Assert.Equal(0, layout.SpreadCount);
        Assert.Null(layout.GetSpread(0));
    }

    [Theory]
    [InlineData(ReadingMode.SinglePage)]
    [InlineData(ReadingMode.Webtoon)]
    public void BuildLayout_SingleSlotModes_MapsOnePagePerSpread(ReadingMode mode)
    {
        var dims = new[] { Portrait, Wide, Portrait };
        var layout = SpreadLayoutEngine.BuildLayout(dims.Length, mode, ReadingDirection.LeftToRight, dims);

        Assert.Equal(3, layout.SpreadCount);
        for (var i = 0; i < dims.Length; i++)
        {
            var slot = layout.Spreads[i];
            Assert.Equal(i, slot.SpreadIndex);
            Assert.Equal(i, slot.PrimaryPageIndex);
            Assert.Null(slot.SecondaryPageIndex);
            Assert.False(slot.IsPaired);
            Assert.False(slot.IsCoverOffset);
            Assert.Equal(i, layout.GetSpreadIndexForPage(i));
            Assert.Equal(i == 1, slot.IsWidePage);
        }
    }

    [Fact]
    public void BuildLayout_DoublePageRtlWithCoverOffset_EvenCount_PairsAndReversesDisplayOrder()
    {
        var layout = SpreadLayoutEngine.BuildLayout(
            pageCount: 6,
            ReadingMode.DoublePage,
            ReadingDirection.RightToLeft,
            options: new SpreadLayoutOptions { OffsetFirstPage = true });

        Assert.Equal(4, layout.SpreadCount);

        Assert.Equal([0], layout.Spreads[0].LogicalPageIndices);
        Assert.Equal([0], layout.Spreads[0].DisplayPageIndices);
        Assert.True(layout.Spreads[0].IsCoverOffset);

        Assert.Equal([1, 2], layout.Spreads[1].LogicalPageIndices);
        Assert.Equal([2, 1], layout.Spreads[1].DisplayPageIndices);
        Assert.True(layout.Spreads[1].IsPaired);

        Assert.Equal([3, 4], layout.Spreads[2].LogicalPageIndices);
        Assert.Equal([4, 3], layout.Spreads[2].DisplayPageIndices);

        Assert.Equal([5], layout.Spreads[3].LogicalPageIndices);
        Assert.False(layout.Spreads[3].IsPaired);

        Assert.Equal(0, layout.GetSpreadIndexForPage(0));
        Assert.Equal(1, layout.GetSpreadIndexForPage(1));
        Assert.Equal(1, layout.GetSpreadIndexForPage(2));
        Assert.Equal(2, layout.GetSpreadIndexForPage(3));
        Assert.Equal(2, layout.GetSpreadIndexForPage(4));
        Assert.Equal(3, layout.GetSpreadIndexForPage(5));
    }

    [Fact]
    public void BuildLayout_DoublePageLtrWithoutCoverOffset_OddCount_PairsFromPageZero()
    {
        var layout = SpreadLayoutEngine.BuildLayout(
            pageCount: 5,
            ReadingMode.DoublePage,
            ReadingDirection.LeftToRight,
            options: new SpreadLayoutOptions { OffsetFirstPage = false });

        Assert.Equal(3, layout.SpreadCount);

        Assert.Equal([0, 1], layout.Spreads[0].LogicalPageIndices);
        Assert.Equal([0, 1], layout.Spreads[0].DisplayPageIndices);
        Assert.False(layout.Spreads[0].IsCoverOffset);

        Assert.Equal([2, 3], layout.Spreads[1].LogicalPageIndices);
        Assert.Equal([2, 3], layout.Spreads[1].DisplayPageIndices);

        Assert.Equal([4], layout.Spreads[2].LogicalPageIndices);
        Assert.False(layout.Spreads[2].IsPaired);
    }

    [Fact]
    public void BuildLayout_DoublePageWithWideSpreadInMiddle_IsolatesWideAndPrecedingPage()
    {
        // Pages: 0=cover, 1=portrait, 2=portrait, 3=portrait, 4=wide, 5=wide, 6=portrait, 7=portrait
        var dims = new[] { Portrait, Portrait, Portrait, Portrait, Wide, Wide, Portrait, Portrait };
        var layout = SpreadLayoutEngine.BuildLayout(
            dims.Length,
            ReadingMode.DoublePage,
            ReadingDirection.RightToLeft,
            dims,
            new SpreadLayoutOptions { OffsetFirstPage = true });

        Assert.Equal(6, layout.SpreadCount);

        Assert.Equal([0], layout.Spreads[0].LogicalPageIndices);
        Assert.True(layout.Spreads[0].IsCoverOffset);

        Assert.Equal([1, 2], layout.Spreads[1].LogicalPageIndices);
        Assert.Equal([2, 1], layout.Spreads[1].DisplayPageIndices);

        Assert.Equal([3], layout.Spreads[2].LogicalPageIndices);
        Assert.False(layout.Spreads[2].IsWidePage);
        Assert.False(layout.Spreads[2].IsPaired);

        Assert.Equal([4], layout.Spreads[3].LogicalPageIndices);
        Assert.True(layout.Spreads[3].IsWidePage);

        Assert.Equal([5], layout.Spreads[4].LogicalPageIndices);
        Assert.True(layout.Spreads[4].IsWidePage);

        Assert.Equal([6, 7], layout.Spreads[5].LogicalPageIndices);
        Assert.Equal([7, 6], layout.Spreads[5].DisplayPageIndices);

        for (var i = 0; i < dims.Length; i++)
        {
            var spreadIndex = layout.GetSpreadIndexForPage(i);
            Assert.True(layout.Spreads[spreadIndex].ContainsPage(i));
        }
    }

    [Fact]
    public void BuildLayout_DoublePageWithoutCoverOffset_WidePageZero_RenderedSolo()
    {
        var dims = new[] { Wide, Portrait, Portrait };
        var layout = SpreadLayoutEngine.BuildLayout(
            dims.Length,
            ReadingMode.DoublePage,
            ReadingDirection.LeftToRight,
            dims,
            new SpreadLayoutOptions { OffsetFirstPage = false });

        Assert.Equal(2, layout.SpreadCount);
        Assert.Equal([0], layout.Spreads[0].LogicalPageIndices);
        Assert.True(layout.Spreads[0].IsWidePage);
        Assert.False(layout.Spreads[0].IsCoverOffset);

        Assert.Equal([1, 2], layout.Spreads[1].LogicalPageIndices);
        Assert.Equal([1, 2], layout.Spreads[1].DisplayPageIndices);
    }

    [Fact]
    public void BuildLayout_DoublePageWithCoverOffset_WideCoverPage_MarksBothFlags()
    {
        var dims = new[] { Wide, Portrait, Portrait };
        var layout = SpreadLayoutEngine.BuildLayout(
            dims.Length,
            ReadingMode.DoublePage,
            ReadingDirection.RightToLeft,
            dims,
            new SpreadLayoutOptions { OffsetFirstPage = true });

        Assert.Equal(2, layout.SpreadCount);
        Assert.True(layout.Spreads[0].IsCoverOffset);
        Assert.True(layout.Spreads[0].IsWidePage);
        Assert.Equal([2, 1], layout.Spreads[1].DisplayPageIndices);
    }

    [Fact]
    public void BuildLayout_AspectRatioAtThresholdBoundary_RequiresStrictGreaterThan()
    {
        var exactThreshold = new PageDimensions(105, 100);
        var justAbove = new PageDimensions(106, 100);
        var dims = new[] { exactThreshold, Portrait, justAbove };

        var layout = SpreadLayoutEngine.BuildLayout(
            dims.Length,
            ReadingMode.DoublePage,
            ReadingDirection.LeftToRight,
            dims,
            new SpreadLayoutOptions { OffsetFirstPage = false, WidePageAspectRatioThreshold = 1.05 });

        Assert.Equal(2, layout.SpreadCount);
        Assert.Equal([0, 1], layout.Spreads[0].LogicalPageIndices);
        Assert.Equal([2], layout.Spreads[1].LogicalPageIndices);
        Assert.True(layout.Spreads[1].IsWidePage);
    }

    [Fact]
    public void GetSpreadIndexForPage_OutOfRange_ThrowsArgumentOutOfRangeException()
    {
        var layout = SpreadLayoutEngine.BuildLayout(3, ReadingMode.SinglePage, ReadingDirection.LeftToRight);

        Assert.Throws<ArgumentOutOfRangeException>(() => layout.GetSpreadIndexForPage(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.GetSpreadIndexForPage(3));
    }

    [Fact]
    public void BuildLayout_InvalidArguments_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SpreadLayoutEngine.BuildLayout(-1, ReadingMode.SinglePage, ReadingDirection.LeftToRight));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SpreadLayoutEngine.BuildLayout(
                2,
                ReadingMode.DoublePage,
                ReadingDirection.LeftToRight,
                options: new SpreadLayoutOptions { WidePageAspectRatioThreshold = 0 }));
    }
}
