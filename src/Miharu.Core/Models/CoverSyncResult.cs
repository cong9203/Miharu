namespace Miharu.Core.Models;

/// <summary>
/// Summarizes the outcome of synchronizing cover thumbnails and dominant colors for a library root.
/// </summary>
public sealed record CoverSyncResult(
    int Updated,
    int Skipped,
    int Failed,
    IReadOnlyList<string> Warnings);
