namespace Miharu.Core.Pixiv;

/// <summary>
/// Content age-rating filter for Pixiv browsing sources.
/// </summary>
public enum PixivAgeFilter
{
    AllAge = 0,
    R18 = 1
}

/// <summary>
/// Feed mode selector for the unified Pixiv Browse tab.
/// </summary>
public enum PixivBrowseFeed
{
    Recommended = 0,
    Daily = 1,
    Weekly = 2,
    Monthly = 3
}

/// <summary>
/// Ranking time period for Pixiv Rankings.
/// </summary>
public enum PixivRankingPeriod
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2
}

/// <summary>
/// Search target scope in the Pixiv Top Card search bar.
/// </summary>
public enum PixivSearchScope
{
    Tags = 0,
    Title = 1,
    Artist = 2
}
