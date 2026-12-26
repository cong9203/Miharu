namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Represents a single rendered slot containing one or two pages in a spread layout.
/// </summary>
public sealed record SpreadSlot(
    int SpreadIndex,
    int PrimaryPageIndex,
    int? SecondaryPageIndex,
    IReadOnlyList<int> LogicalPageIndices,
    IReadOnlyList<int> DisplayPageIndices,
    bool IsWidePage,
    bool IsCoverOffset)
{
    /// <summary>
    /// Gets a value indicating whether this slot pairs two pages side by side.
    /// </summary>
    public bool IsPaired => SecondaryPageIndex.HasValue;

    /// <summary>
    /// Determines whether the specified zero-based page index belongs to this spread slot.
    /// </summary>
    public bool ContainsPage(int pageIndex) =>
        pageIndex == PrimaryPageIndex || pageIndex == SecondaryPageIndex;
}
