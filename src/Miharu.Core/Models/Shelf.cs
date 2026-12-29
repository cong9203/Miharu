namespace Miharu.Core.Models;

/// <summary>
/// Represents a user-created virtual collection (shelf) for grouping local library series
/// without moving or modifying any folders or files on disk.
/// </summary>
public sealed record Shelf(
    Guid Id,
    string Name,
    int SortOrder,
    DateTimeOffset CreatedAtUtc)
{
    public const int MaxCustomShelves = 4;
    public const int MaxNameLength = 40;
}
