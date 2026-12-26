namespace Miharu.Core.Models;

/// <summary>
/// Represents a configured root directory or external source collection tracked in the library.
/// </summary>
public sealed record LibraryRoot(
    Guid Id,
    string Name,
    string Path,
    SourceType SourceType,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastScannedAtUtc = null);
