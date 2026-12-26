namespace Miharu.Core.Models;

/// <summary>
/// Summarizes aggregate chapter completion and most recent reading activity for a single <see cref="Series"/>.
/// </summary>
public sealed record SeriesProgressSummary(
    Guid SeriesId,
    int TotalChapters,
    int CompletedChapters,
    DateTimeOffset? LastReadAtUtc);
