namespace Miharu.Core.Models;

/// <summary>
/// Structured metadata parsed from a <c>ComicInfo.xml</c> document.
/// </summary>
public sealed record ComicInfoMetadata(
    string? Title = null,
    string? Series = null,
    string? Number = null,
    string? Volume = null,
    string? Summary = null,
    string? Writer = null,
    string? Penciller = null,
    string? Genre = null,
    string? Tags = null,
    int? PageCount = null,
    int? Year = null,
    string? Characters = null)
{
    /// <summary>
    /// Returns the unified author value, preferring <see cref="Writer"/> and falling back to <see cref="Penciller"/>.
    /// </summary>
    public string? GetResolvedAuthor()
    {
        if (!string.IsNullOrWhiteSpace(Writer))
        {
            return Writer.Trim();
        }

        if (!string.IsNullOrWhiteSpace(Penciller))
        {
            return Penciller.Trim();
        }

        return null;
    }

    /// <summary>
    /// Combines <see cref="Genre"/> and <see cref="Tags"/> into a single normalized comma-separated string, or <see langword="null"/> if empty.
    /// </summary>
    public string? GetCombinedTags()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();

        AppendSplit(Genre, seen, parts);
        AppendSplit(Tags, seen, parts);

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static void AppendSplit(string? value, HashSet<string> seen, List<string> parts)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(raw))
            {
                parts.Add(raw);
            }
        }
    }
}
