using Miharu.Core.Models;

namespace Miharu.ReadingEngine.Layout;

/// <summary>
/// Immutable mapping between individual pages and rendered spread slots for a chapter.
/// </summary>
public sealed class SpreadLayout
{
    private readonly int[] _pageToSpreadIndex;

    internal SpreadLayout(
        ReadingMode mode,
        ReadingDirection direction,
        int totalPages,
        IReadOnlyList<SpreadSlot> spreads,
        int[] pageToSpreadIndex)
    {
        Mode = mode;
        Direction = direction;
        TotalPages = totalPages;
        Spreads = spreads;
        _pageToSpreadIndex = pageToSpreadIndex;
    }

    /// <summary>
    /// Gets the reading mode used to construct this layout.
    /// </summary>
    public ReadingMode Mode { get; }

    /// <summary>
    /// Gets the reading direction used to order paired spreads.
    /// </summary>
    public ReadingDirection Direction { get; }

    /// <summary>
    /// Gets the total number of individual pages in this layout.
    /// </summary>
    public int TotalPages { get; }

    /// <summary>
    /// Gets the ordered collection of spread slots.
    /// </summary>
    public IReadOnlyList<SpreadSlot> Spreads { get; }

    /// <summary>
    /// Gets the total number of spread slots.
    /// </summary>
    public int SpreadCount => Spreads.Count;

    /// <summary>
    /// Gets a value indicating whether this layout contains no pages.
    /// </summary>
    public bool IsEmpty => TotalPages == 0;

    /// <summary>
    /// Returns an empty layout for the specified mode and direction.
    /// </summary>
    public static SpreadLayout Empty(ReadingMode mode, ReadingDirection direction) =>
        new(mode, direction, 0, [], []);

    /// <summary>
    /// Returns the zero-based spread index containing the specified page index in O(1) time.
    /// </summary>
    public int GetSpreadIndexForPage(int pageIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, TotalPages);

        return _pageToSpreadIndex[pageIndex];
    }

    /// <summary>
    /// Returns the spread slot at the specified zero-based index, or <c>null</c> if out of range.
    /// </summary>
    public SpreadSlot? GetSpread(int spreadIndex) =>
        spreadIndex >= 0 && spreadIndex < Spreads.Count ? Spreads[spreadIndex] : null;
}
