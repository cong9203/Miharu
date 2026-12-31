using Miharu.Core.Models;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Curated selectable custom shelf icon option for the New / Edit Shelf modal picker.
/// </summary>
public sealed record ShelfIconOption(string Key, MiharuIconKind IconKind, string Label);

/// <summary>
/// Zero-reflection compile-time mapper between persisted <see cref="Shelf.IconKey"/> strings
/// and <see cref="MiharuIconKind"/> values.
/// </summary>
public static class ShelfIconHelper
{
    /// <summary>
    /// Curated 12-icon palette rendered in the New / Edit Shelf modal picker (<c>6×2</c>).
    /// </summary>
    public static readonly IReadOnlyList<ShelfIconOption> Options =
    [
        new("BookOpen", MiharuIconKind.BookOpen, "Book"),
        new("BookmarkSimple", MiharuIconKind.BookmarkSimple, "Bookmark"),
        new("Heart", MiharuIconKind.Heart, "Heart"),
        new("Star", MiharuIconKind.Star, "Star"),
        new("Sparkle", MiharuIconKind.Sparkle, "Sparkle"),
        new("Flame", MiharuIconKind.Flame, "Flame"),
        new("Crown", MiharuIconKind.Crown, "Crown"),
        new("Lightning", MiharuIconKind.Lightning, "Lightning"),
        new("Folder", MiharuIconKind.Folder, "Folder"),
        new("Archive", MiharuIconKind.Archive, "Archive"),
        new("Tag", MiharuIconKind.Tag, "Tag"),
        new("Palette", MiharuIconKind.Palette, "Palette")
    ];

    /// <summary>
    /// Resolves a persisted shelf icon key to its <see cref="MiharuIconKind"/>, defaulting to <see cref="MiharuIconKind.BookOpen"/>.
    /// </summary>
    public static MiharuIconKind ResolveIconKind(string? iconKey) => Shelf.NormalizeIconKey(iconKey) switch
    {
        "BookmarkSimple" => MiharuIconKind.BookmarkSimple,
        "Heart" => MiharuIconKind.Heart,
        "Star" => MiharuIconKind.Star,
        "Sparkle" => MiharuIconKind.Sparkle,
        "Flame" => MiharuIconKind.Flame,
        "Crown" => MiharuIconKind.Crown,
        "Lightning" => MiharuIconKind.Lightning,
        "Folder" => MiharuIconKind.Folder,
        "Archive" => MiharuIconKind.Archive,
        "Tag" => MiharuIconKind.Tag,
        "Palette" => MiharuIconKind.Palette,
        _ => MiharuIconKind.BookOpen
    };
}
