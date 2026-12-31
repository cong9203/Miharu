namespace Miharu.Core.Models;

/// <summary>
/// Represents a user-created virtual collection (shelf) for grouping local library series
/// without moving or modifying any folders or files on disk.
/// </summary>
public sealed record Shelf(
    Guid Id,
    string Name,
    int SortOrder,
    DateTimeOffset CreatedAtUtc,
    string IconKey = Shelf.DefaultIconKey)
{
    public const int MaxCustomShelves = 4;
    public const int MaxNameLength = 40;
    public const string DefaultIconKey = "BookOpen";

    /// <summary>
    /// Curated icon keys persisted in SQLite for custom shelves (matched to official Phosphor Bold/Fill paths).
    /// </summary>
    public static readonly string[] AllowedIconKeys =
    [
        "BookOpen",
        "BookmarkSimple",
        "Heart",
        "Star",
        "Sparkle",
        "Flame",
        "Crown",
        "Lightning",
        "Folder",
        "Archive",
        "Tag",
        "Palette"
    ];

    /// <summary>
    /// Sanitizes an icon key against <see cref="AllowedIconKeys"/>, falling back to <see cref="DefaultIconKey"/>.
    /// </summary>
    public static string NormalizeIconKey(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
        {
            return DefaultIconKey;
        }

        string trimmed = iconKey.Trim();
        foreach (string allowed in AllowedIconKeys)
        {
            if (string.Equals(allowed, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return allowed;
            }
        }

        return DefaultIconKey;
    }
}
