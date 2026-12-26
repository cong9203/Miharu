using Miharu.Core.Sorting;

namespace Miharu.Core.Tests;

public sealed class NaturalStringComparerTests
{
    [Fact]
    public void Sort_ChaptersAndDecimals_UsesNaturalOrder()
    {
        var input = new[]
        {
            "Ch 10",
            "Vol 1 Ch 2",
            "Ch 2",
            "Vol 1 Ch 1.5",
            "Vol 1 Ch 10",
            "Ch 1.10",
            "Ch 1.2",
            "Ch 1"
        };

        var sorted = input.OrderBy(static s => s, NaturalStringComparer.OrdinalIgnoreCase).ToArray();

        Assert.Equal(
            [
                "Ch 1",
                "Ch 1.2",
                "Ch 1.10",
                "Ch 2",
                "Ch 10",
                "Vol 1 Ch 1.5",
                "Vol 1 Ch 2",
                "Vol 1 Ch 10"
            ],
            sorted);
    }

    [Fact]
    public void Sort_PageFileNamesWithMixedPadding_OrdersNaturally()
    {
        var input = new[]
        {
            "page_10.jpg",
            "page_001.jpg",
            "page_2.jpg",
            "page_03.jpg",
            "page_100.jpg"
        };

        var sorted = input.OrderBy(static s => s, NaturalStringComparer.OrdinalIgnoreCase).ToArray();

        Assert.Equal(
            [
                "page_001.jpg",
                "page_2.jpg",
                "page_03.jpg",
                "page_10.jpg",
                "page_100.jpg"
            ],
            sorted);
    }

    [Fact]
    public void Compare_VeryLargeNumbers_DoesNotOverflow()
    {
        var a = "Ch 99999999999999999999999999999999";
        var b = "Ch 100000000000000000000000000000000";

        Assert.True(NaturalStringComparer.OrdinalIgnoreCase.Compare(a, b) < 0);
        Assert.True(NaturalStringComparer.OrdinalIgnoreCase.Compare(b, a) > 0);
    }

    [Fact]
    public void Compare_LeadingZeroTieBreaker_IsAntisymmetric()
    {
        var comparer = NaturalStringComparer.OrdinalIgnoreCase;

        Assert.True(comparer.Compare("Ch 2", "Ch 02") < 0);
        Assert.True(comparer.Compare("Ch 02", "Ch 2") > 0);
        Assert.Equal(0, comparer.Compare("ch 2", "CH 2"));
    }

    [Fact]
    public void Compare_NullValues_OrdersNullFirst()
    {
        var comparer = NaturalStringComparer.OrdinalIgnoreCase;

        Assert.Equal(0, comparer.Compare(null, null));
        Assert.True(comparer.Compare(null, "Ch 1") < 0);
        Assert.True(comparer.Compare("Ch 1", null) > 0);
    }

    [Fact]
    public void Compare_OrdinalVsIgnoreCase_RespectsCaseSensitivity()
    {
        Assert.Equal(0, NaturalStringComparer.OrdinalIgnoreCase.Compare("chapter 1", "Chapter 1"));
        Assert.NotEqual(0, NaturalStringComparer.Ordinal.Compare("chapter 1", "Chapter 1"));
    }
}
