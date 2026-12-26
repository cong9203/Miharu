namespace Miharu.Core.Models;

/// <summary>
/// Stores a user's reading progress and reader preferences for a chapter.
/// </summary>
public sealed record ReadingProgress(
    Guid ChapterId,
    Guid SeriesId,
    int CurrentPageIndex,
    int TotalPages,
    bool IsCompleted,
    ReadingMode ReadingMode,
    ReadingDirection ReadingDirection,
    DateTimeOffset LastReadAtUtc);
