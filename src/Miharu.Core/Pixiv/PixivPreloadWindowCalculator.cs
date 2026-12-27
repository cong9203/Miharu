namespace Miharu.Core.Pixiv;

/// <summary>
/// Computes priority-ordered forward page indices for Pixiv Direct Stream Reading,
/// honoring the discrete <c>0..5</c> Preload Next Pages preference.
/// </summary>
public static class PixivPreloadWindowCalculator
{
    public const int MinPreloadNextPages = 0;
    public const int MaxPreloadNextPages = 5;

    /// <summary>
    /// Clamps a configured preload count to the supported discrete range <c>[0, 5]</c>.
    /// </summary>
    public static int ClampPreloadCount(int preloadNextPages) =>
        Math.Clamp(preloadNextPages, MinPreloadNextPages, MaxPreloadNextPages);

    /// <summary>
    /// Computes the ordered list of page indices to keep loaded/preloaded:
    /// active visible page(s) first, followed by up to <paramref name="preloadNextPages"/> subsequent pages.
    /// </summary>
    public static IReadOnlyList<int> ComputeForwardWindow(
        int currentPageIndex,
        int totalPages,
        int preloadNextPages,
        IReadOnlyList<int>? visiblePageIndices = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalPages);

        if (totalPages == 0)
        {
            return [];
        }

        int clampedCurrent = Math.Clamp(currentPageIndex, 0, totalPages - 1);
        int clampedPreload = ClampPreloadCount(preloadNextPages);

        var result = new List<int>(Math.Max(1, (visiblePageIndices?.Count ?? 1) + clampedPreload));
        var seen = new HashSet<int>();
        int anchor = clampedCurrent;

        if (visiblePageIndices is { Count: > 0 })
        {
            foreach (int index in visiblePageIndices)
            {
                if (index >= 0 && index < totalPages && seen.Add(index))
                {
                    result.Add(index);
                    if (index > anchor)
                    {
                        anchor = index;
                    }
                }
            }
        }

        if (result.Count == 0 && seen.Add(clampedCurrent))
        {
            result.Add(clampedCurrent);
        }

        for (int offset = 1; offset <= clampedPreload; offset++)
        {
            int nextIndex = anchor + offset;
            if (nextIndex >= totalPages)
            {
                break;
            }

            if (seen.Add(nextIndex))
            {
                result.Add(nextIndex);
            }
        }

        return result;
    }
}
