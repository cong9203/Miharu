using Miharu.Core.Models;

namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Builds single-page, double-page (RTL/LTR with cover offset and wide-page detection), and webtoon spread layouts.
/// </summary>
public static class SpreadLayoutEngine
{
    /// <summary>
    /// Calculates an immutable <see cref="SpreadLayout"/> for a chapter.
    /// </summary>
    public static SpreadLayout BuildLayout(
        int pageCount,
        ReadingMode mode,
        ReadingDirection direction,
        IReadOnlyList<PageDimensions>? pageDimensions = null,
        SpreadLayoutOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);

        var effectiveOptions = options ?? SpreadLayoutOptions.Default;
        effectiveOptions.Validate();

        if (pageCount == 0)
        {
            return SpreadLayout.Empty(mode, direction);
        }

        return mode switch
        {
            ReadingMode.SinglePage or ReadingMode.Webtoon => BuildSingleSlotLayout(pageCount, mode, direction, pageDimensions, effectiveOptions),
            ReadingMode.DoublePage => BuildDoublePageLayout(pageCount, direction, pageDimensions, effectiveOptions),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported reading mode.")
        };
    }

    private static SpreadLayout BuildSingleSlotLayout(
        int pageCount,
        ReadingMode mode,
        ReadingDirection direction,
        IReadOnlyList<PageDimensions>? pageDimensions,
        SpreadLayoutOptions options)
    {
        var spreads = new SpreadSlot[pageCount];
        var pageToSpread = new int[pageCount];

        for (var i = 0; i < pageCount; i++)
        {
            var isWide = IsWidePage(pageDimensions, i, options.WidePageAspectRatioThreshold);
            int[] indices = [i];
            spreads[i] = new SpreadSlot(
                SpreadIndex: i,
                PrimaryPageIndex: i,
                SecondaryPageIndex: null,
                LogicalPageIndices: indices,
                DisplayPageIndices: indices,
                IsWidePage: isWide,
                IsCoverOffset: false);
            pageToSpread[i] = i;
        }

        return new SpreadLayout(mode, direction, pageCount, spreads, pageToSpread);
    }

    private static SpreadLayout BuildDoublePageLayout(
        int pageCount,
        ReadingDirection direction,
        IReadOnlyList<PageDimensions>? pageDimensions,
        SpreadLayoutOptions options)
    {
        var spreads = new List<SpreadSlot>(pageCount);
        var pageToSpread = new int[pageCount];
        var threshold = options.WidePageAspectRatioThreshold;
        var index = 0;

        while (index < pageCount)
        {
            var spreadIndex = spreads.Count;
            var isCurrentWide = IsWidePage(pageDimensions, index, threshold);

            if (index == 0 && options.OffsetFirstPage)
            {
                int[] solo = [0];
                spreads.Add(new SpreadSlot(
                    SpreadIndex: spreadIndex,
                    PrimaryPageIndex: 0,
                    SecondaryPageIndex: null,
                    LogicalPageIndices: solo,
                    DisplayPageIndices: solo,
                    IsWidePage: isCurrentWide,
                    IsCoverOffset: true));
                pageToSpread[0] = spreadIndex;
                index++;
                continue;
            }

            if (isCurrentWide)
            {
                int[] solo = [index];
                spreads.Add(new SpreadSlot(
                    SpreadIndex: spreadIndex,
                    PrimaryPageIndex: index,
                    SecondaryPageIndex: null,
                    LogicalPageIndices: solo,
                    DisplayPageIndices: solo,
                    IsWidePage: true,
                    IsCoverOffset: false));
                pageToSpread[index] = spreadIndex;
                index++;
                continue;
            }

            if (index + 1 < pageCount && !IsWidePage(pageDimensions, index + 1, threshold))
            {
                var primary = index;
                var secondary = index + 1;
                int[] logical = [primary, secondary];
                int[] display = direction == ReadingDirection.RightToLeft
                    ? [secondary, primary]
                    : [primary, secondary];

                spreads.Add(new SpreadSlot(
                    SpreadIndex: spreadIndex,
                    PrimaryPageIndex: primary,
                    SecondaryPageIndex: secondary,
                    LogicalPageIndices: logical,
                    DisplayPageIndices: display,
                    IsWidePage: false,
                    IsCoverOffset: false));
                pageToSpread[primary] = spreadIndex;
                pageToSpread[secondary] = spreadIndex;
                index += 2;
                continue;
            }

            int[] trailing = [index];
            spreads.Add(new SpreadSlot(
                SpreadIndex: spreadIndex,
                PrimaryPageIndex: index,
                SecondaryPageIndex: null,
                LogicalPageIndices: trailing,
                DisplayPageIndices: trailing,
                IsWidePage: false,
                IsCoverOffset: false));
            pageToSpread[index] = spreadIndex;
            index++;
        }

        return new SpreadLayout(ReadingMode.DoublePage, direction, pageCount, spreads, pageToSpread);
    }

    private static bool IsWidePage(IReadOnlyList<PageDimensions>? pageDimensions, int pageIndex, double threshold) =>
        pageDimensions is not null &&
        pageIndex < pageDimensions.Count &&
        pageDimensions[pageIndex].IsWide(threshold);
}
