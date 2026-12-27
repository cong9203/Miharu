using Miharu.Core.Pixiv;

namespace Miharu.Core.Tests;

public sealed class PixivCoreTests
{
    [Theory]
    [InlineData("https://www.pixiv.net/artworks/12345678", 12345678L)]
    [InlineData("https://www.pixiv.net/en/artworks/98765432", 98765432L)]
    [InlineData("pixiv.net/artworks/11223344?ref=share", 11223344L)]
    [InlineData("https://www.pixiv.net/member_illust.php?mode=medium&illust_id=55667788", 55667788L)]
    public void PixivUrlParser_ParsesArtworkUrls(string url, long expectedId)
    {
        bool parsed = PixivUrlParser.TryParse(url, out PixivUrlTarget? target);

        Assert.True(parsed);
        Assert.NotNull(target);
        Assert.Equal(PixivUrlKind.Artwork, target.Kind);
        Assert.Equal(expectedId, target.NumericId);
    }

    [Theory]
    [InlineData("https://www.pixiv.net/users/424242", 424242L)]
    [InlineData("https://www.pixiv.net/en/users/777888/artworks", 777888L)]
    [InlineData("pixiv.net/users/999000", 999000L)]
    [InlineData("https://www.pixiv.net/member.php?id=12345", 12345L)]
    public void PixivUrlParser_ParsesArtistUrls(string url, long expectedId)
    {
        bool parsed = PixivUrlParser.TryParse(url, out PixivUrlTarget? target);

        Assert.True(parsed);
        Assert.NotNull(target);
        Assert.Equal(PixivUrlKind.Artist, target.Kind);
        Assert.Equal(expectedId, target.NumericId);
    }

    [Theory]
    [InlineData("https://www.pixiv.net/tags/%E5%8E%9F%E7%A5%9E/artworks", "原神")]
    [InlineData("https://www.pixiv.net/en/tags/landscape/illustrations", "landscape")]
    [InlineData("pixiv.net/tags/blue%20sky", "blue sky")]
    public void PixivUrlParser_ParsesTagUrls(string url, string expectedTag)
    {
        bool parsed = PixivUrlParser.TryParse(url, out PixivUrlTarget? target);

        Assert.True(parsed);
        Assert.NotNull(target);
        Assert.Equal(PixivUrlKind.Tag, target.Kind);
        Assert.Equal(expectedTag, target.TagName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://example.com/artworks/12345")]
    [InlineData("https://www.pixiv.net/artworks/notanumber")]
    [InlineData("just a search tag")]
    public void PixivUrlParser_RejectsNonPixivOrInvalidInputs(string? input)
    {
        bool parsed = PixivUrlParser.TryParse(input, out PixivUrlTarget? target);

        Assert.False(parsed);
        Assert.Null(target);
    }

    [Fact]
    public void PixivUrlParser_NormalizeTagInput_AcceptsRawTagOrTagUrl()
    {
        Assert.Equal("原神", PixivUrlParser.NormalizeTagInput("https://www.pixiv.net/tags/%E5%8E%9F%E7%A5%9E/artworks"));
        Assert.Equal("landscape", PixivUrlParser.NormalizeTagInput("  landscape  "));
        Assert.Null(PixivUrlParser.NormalizeTagInput("   "));
    }

    [Fact]
    public void PixivPageImageUrls_ResolveUrl_MapsReadingQualityExactAndFallbacks()
    {
        var urls = new PixivPageImageUrls(
            SquareMedium: "https://i.pximg.net/sq.jpg",
            Medium: "https://i.pximg.net/med.jpg",
            Large: "https://i.pximg.net/large.jpg",
            Original: "https://i.pximg.net/orig.png");

        Assert.Equal("https://i.pximg.net/med.jpg", urls.ResolveUrl(PixivReadingQuality.Fast));
        Assert.Equal("https://i.pximg.net/large.jpg", urls.ResolveUrl(PixivReadingQuality.Good));
        Assert.Equal("https://i.pximg.net/orig.png", urls.ResolveUrl(PixivReadingQuality.Original));

        // Ugoira safeguard: always resolves static preview frame (large/medium) rather than zip/original.
        Assert.Equal("https://i.pximg.net/med.jpg", urls.ResolveUrl(PixivReadingQuality.Fast, isUgoira: true));
        Assert.Equal("https://i.pximg.net/large.jpg", urls.ResolveUrl(PixivReadingQuality.Good, isUgoira: true));
        Assert.Equal("https://i.pximg.net/large.jpg", urls.ResolveUrl(PixivReadingQuality.Original, isUgoira: true));

        // Fallback when Original is absent.
        var noOriginal = new PixivPageImageUrls("sq", "med", "large", string.Empty);
        Assert.Equal("large", noOriginal.ResolveUrl(PixivReadingQuality.Original));
    }

    [Theory]
    [InlineData(0, new[] { 2 })]
    [InlineData(1, new[] { 2, 3 })]
    [InlineData(2, new[] { 2, 3, 4 })]
    [InlineData(3, new[] { 2, 3, 4, 5 })]
    [InlineData(4, new[] { 2, 3, 4, 5, 6 })]
    [InlineData(5, new[] { 2, 3, 4, 5, 6, 7 })]
    public void PixivPreloadWindowCalculator_ComputesDiscreteForwardWindows0Through5(int preloadNextPages, int[] expected)
    {
        IReadOnlyList<int> window = PixivPreloadWindowCalculator.ComputeForwardWindow(
            currentPageIndex: 2,
            totalPages: 10,
            preloadNextPages: preloadNextPages);

        Assert.Equal(expected, window);
    }

    [Fact]
    public void PixivPreloadWindowCalculator_ClampsBoundariesAndHandlesSpreads()
    {
        // Out-of-range preload values clamp to [0, 5] and never exceed totalPages - 1.
        IReadOnlyList<int> clampedEnd = PixivPreloadWindowCalculator.ComputeForwardWindow(8, totalPages: 10, preloadNextPages: 99);
        Assert.Equal([8, 9], clampedEnd);

        IReadOnlyList<int> clampedNeg = PixivPreloadWindowCalculator.ComputeForwardWindow(3, totalPages: 10, preloadNextPages: -3);
        Assert.Equal([3], clampedNeg);

        // Double-page spread showing pages [1, 2] with preload 2 -> [1, 2, 3, 4].
        IReadOnlyList<int> spreadWindow = PixivPreloadWindowCalculator.ComputeForwardWindow(
            currentPageIndex: 1,
            totalPages: 8,
            preloadNextPages: 2,
            visiblePageIndices: [1, 2]);
        Assert.Equal([1, 2, 3, 4], spreadWindow);
    }

    [Fact]
    public void PixivRankingModeMapper_MapsModesAndStepsMonthlyR18ToWeekly()
    {
        Assert.Equal("day", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.AllAge, PixivRankingPeriod.Daily));
        Assert.Equal("week", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.AllAge, PixivRankingPeriod.Weekly));
        Assert.Equal("month", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.AllAge, PixivRankingPeriod.Monthly));

        Assert.True(PixivRankingModeMapper.IsSupported(PixivAgeFilter.AllAge, PixivRankingPeriod.Monthly));
        Assert.False(PixivRankingModeMapper.IsSupported(PixivAgeFilter.R18, PixivRankingPeriod.Monthly));
        Assert.Equal(PixivRankingPeriod.Weekly, PixivRankingModeMapper.GetEffectivePeriod(PixivAgeFilter.R18, PixivRankingPeriod.Monthly));

        Assert.Equal("day_r18", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.R18, PixivRankingPeriod.Daily));
        Assert.Equal("week_r18", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.R18, PixivRankingPeriod.Weekly));
        Assert.Equal("week_r18", PixivRankingModeMapper.ToApiMode(PixivAgeFilter.R18, PixivRankingPeriod.Monthly));
    }
}
