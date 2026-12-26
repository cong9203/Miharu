namespace Miharu.Core.Models;

/// <summary>
/// Represents a manga or comic series independent of its underlying source backend.
/// </summary>
public sealed record Series(
    Guid Id,
    Guid LibraryRootId,
    SourceType SourceType,
    string ExternalId,
    string Title,
    string SortTitle,
    string? Summary,
    string? Writer,
    string? Penciller,
    string? Tags,
    string? CoverPath,
    string? DominantColorHex,
    bool IsFavorite,
    ReadingMode? PreferredReadingMode,
    ReadingDirection? PreferredReadingDirection,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    int? Year = null,
    string? Characters = null,
    bool IsMetadataUserEdited = false);
