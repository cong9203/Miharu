namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Supported client-side sort orders for the Library grid.
/// </summary>
public enum LibrarySortOption
{
    TitleAscending,
    RecentlyAdded,
    RecentlyRead
}

/// <summary>
/// Display wrapper for <see cref="LibrarySortOption"/> used by compiled ComboBox bindings.
/// </summary>
public sealed record LibrarySortOptionItem(LibrarySortOption Value, string Label)
{
    public override string ToString() => Label;
}
