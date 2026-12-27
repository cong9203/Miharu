namespace Miharu.Core.Pixiv;

/// <summary>
/// Maps UI age-filter and ranking-period selections to Pixiv <c>/v1/illust/ranking</c> mode parameters.
/// </summary>
public static class PixivRankingModeMapper
{
    /// <summary>
    /// Returns <see langword="false"/> for Monthly R-18, which Pixiv's ranking API does not support.
    /// </summary>
    public static bool IsSupported(PixivAgeFilter ageFilter, PixivRankingPeriod period) =>
        !(ageFilter == PixivAgeFilter.R18 && period == PixivRankingPeriod.Monthly);

    /// <summary>
    /// Steps an unsupported Monthly R-18 selection down to Weekly.
    /// </summary>
    public static PixivRankingPeriod GetEffectivePeriod(PixivAgeFilter ageFilter, PixivRankingPeriod period) =>
        IsSupported(ageFilter, period) ? period : PixivRankingPeriod.Weekly;

    /// <summary>
    /// Converts the filter pair to its exact Pixiv App API <c>mode</c> query string.
    /// </summary>
    public static string ToApiMode(PixivAgeFilter ageFilter, PixivRankingPeriod period)
    {
        PixivRankingPeriod effective = GetEffectivePeriod(ageFilter, period);
        return (ageFilter, effective) switch
        {
            (PixivAgeFilter.AllAge, PixivRankingPeriod.Daily) => "day",
            (PixivAgeFilter.AllAge, PixivRankingPeriod.Weekly) => "week",
            (PixivAgeFilter.AllAge, PixivRankingPeriod.Monthly) => "month",
            (PixivAgeFilter.R18, PixivRankingPeriod.Daily) => "day_r18",
            (PixivAgeFilter.R18, PixivRankingPeriod.Weekly) => "week_r18",
            _ => "day"
        };
    }
}
