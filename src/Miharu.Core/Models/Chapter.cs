namespace Miharu.Core.Models;

/// <summary>
/// Represents a single readable chapter or volume entry belonging to a <see cref="Series"/>.
/// </summary>
public sealed record Chapter(
    Guid Id,
    Guid SeriesId,
    SourceType SourceType,
    string ExternalId,
    string Title,
    string? VolumeName,
    double? VolumeNumber,
    double? ChapterNumber,
    string SortKey,
    ChapterStorageType StorageType,
    string SourcePath,
    int PageCount,
    long FileSizeBytes,
    DateTimeOffset FileModifiedAtUtc,
    string? Summary,
    string? Writer,
    string? Penciller,
    string? Tags,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);
