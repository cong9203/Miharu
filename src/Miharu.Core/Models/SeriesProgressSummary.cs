namespace Miharu.Core.Models;

/// <summary>
/// Summarizes aggregate chapter/page completion and most recent reading activity for a single <see cref="Series"/>.
/// </summary>
public sealed record SeriesProgressSummary(
    Guid SeriesId,
    int TotalChapters,
    int CompletedChapters,
    DateTimeOffset? LastReadAtUtc,
    int TotalPages = 0,
    int ReadPages = 0,
    int StartedChapters = 0);
