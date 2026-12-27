namespace Miharu.Core.Models;

/// <summary>
/// Identifies the metadata dimension used to filter local manga series.
/// </summary>
public enum MetadataFilterKind
{
    Tag,
    Author,
    Character,
    Series
}

/// <summary>
/// Represents an active exact-match metadata filter clicked from Series Details.
/// </summary>
public sealed record MetadataFilter(MetadataFilterKind Kind, string Value)
{
    public string KindLabel => Kind switch
    {
        MetadataFilterKind.Tag => "Tag",
        MetadataFilterKind.Author => "Author",
        MetadataFilterKind.Character => "Character",
        MetadataFilterKind.Series => "Series",
        _ => "Filter"
    };

    public string DisplayLabel => $"{KindLabel}: {Value}";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="series"/> matches this metadata filter.
    /// </summary>
    public bool Matches(Series series)
    {
        ArgumentNullException.ThrowIfNull(series);

        string target = Value.Trim();
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }

        return Kind switch
        {
            MetadataFilterKind.Tag => ContainsExactToken(series.Tags, target),
            MetadataFilterKind.Character => ContainsExactToken(series.Characters, target),
            MetadataFilterKind.Author => ContainsExactToken(series.Author, target),
            MetadataFilterKind.Series => EqualsTrimmedIgnoreCase(series.SeriesName, target),
            _ => false
        };
    }

    private static bool EqualsTrimmedIgnoreCase(string? candidate, string target) =>
        !string.IsNullOrWhiteSpace(candidate) &&
        string.Equals(candidate.Trim(), target, StringComparison.OrdinalIgnoreCase);

    private static bool ContainsExactToken(string? raw, string target)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        foreach (string part in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
