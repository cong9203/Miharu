namespace Miharu.Core.Models;

/// <summary>
/// Editable metadata fields persisted for a <see cref="Series"/> from the Metadata Editor
/// or reloaded from <c>ComicInfo.xml</c>.
/// </summary>
public sealed record SeriesMetadataUpdate(
    string Title,
    string? SeriesName,
    string? Author,
    int? Year,
    string? Tags,
    string? Characters,
    bool IsMetadataUserEdited);
