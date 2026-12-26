namespace Miharu.Core.Models;

/// <summary>
/// Describes a single ordered page inside a chapter archive, directory, or remote source.
/// </summary>
public sealed record PageEntry(
    int Index,
    string Name,
    string RelativePath,
    long? SizeBytes = null);
