namespace Miharu.Core.Models;

/// <summary>
/// Controls how multi-value metadata fields (<c>Author</c>, <c>Tags</c>, <c>Characters</c>)
/// are updated across a batch of series.
/// </summary>
public enum BatchMultiValueMode
{
    Merge = 0,
    Replace = 1
}

/// <summary>
/// Explicit opt-in batch metadata update payload. Only fields whose corresponding <c>Apply*</c>
/// flag is <see langword="true"/> are modified; untouched fields are never wiped.
/// </summary>
public sealed record BatchSeriesMetadataUpdate(
    bool ApplySeriesName = false,
    string? SeriesName = null,
    bool ApplyAuthor = false,
    string? Author = null,
    BatchMultiValueMode AuthorMode = BatchMultiValueMode.Merge,
    bool ApplyYear = false,
    int? Year = null,
    bool ApplyTags = false,
    string? Tags = null,
    BatchMultiValueMode TagsMode = BatchMultiValueMode.Merge,
    bool ApplyCharacters = false,
    string? Characters = null,
    BatchMultiValueMode CharactersMode = BatchMultiValueMode.Merge)
{
    /// <summary>
    /// Returns <see langword="true"/> if at least one field is opted in for update.
    /// </summary>
    public bool HasAnyFieldSelected =>
        ApplySeriesName || ApplyAuthor || ApplyYear || ApplyTags || ApplyCharacters;
}

/// <summary>
/// Pure deterministic merger for applying a <see cref="BatchSeriesMetadataUpdate"/> to a <see cref="Series"/>.
/// </summary>
public static class BatchMetadataMerger
{
    /// <summary>
    /// Produces a <see cref="SeriesMetadataUpdate"/> preserving every field not opted in by <paramref name="update"/>.
    /// </summary>
    public static SeriesMetadataUpdate Apply(Series series, BatchSeriesMetadataUpdate update)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(update);

        string? nextSeriesName = update.ApplySeriesName
            ? NormalizeSingle(update.SeriesName)
            : series.SeriesName;

        string? nextAuthor = update.ApplyAuthor
            ? CombineMultiValue(series.Author, update.Author, update.AuthorMode)
            : series.Author;

        int? nextYear = update.ApplyYear
            ? update.Year
            : series.Year;

        string? nextTags = update.ApplyTags
            ? CombineMultiValue(series.Tags, update.Tags, update.TagsMode)
            : series.Tags;

        string? nextCharacters = update.ApplyCharacters
            ? CombineMultiValue(series.Characters, update.Characters, update.CharactersMode)
            : series.Characters;

        return new SeriesMetadataUpdate(
            Title: series.Title,
            SeriesName: nextSeriesName,
            Author: nextAuthor,
            Year: nextYear,
            Tags: nextTags,
            Characters: nextCharacters,
            IsMetadataUserEdited: true);
    }

    /// <summary>
    /// Parses a comma/semicolon/pipe-delimited metadata string into deduplicated trimmed tokens.
    /// </summary>
    public static List<string> ParseTokens(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in raw.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(part))
            {
                result.Add(part);
            }
        }

        return result;
    }

    /// <summary>
    /// Normalizes a multi-value metadata string into a deduplicated comma-separated value, or <see langword="null"/> if empty.
    /// </summary>
    public static string? NormalizeMultiValue(string? raw)
    {
        List<string> tokens = ParseTokens(raw);
        return tokens.Count == 0 ? null : string.Join(", ", tokens);
    }

    private static string? CombineMultiValue(string? existing, string? incoming, BatchMultiValueMode mode)
    {
        if (mode == BatchMultiValueMode.Replace)
        {
            return NormalizeMultiValue(incoming);
        }

        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string token in ParseTokens(existing))
        {
            if (seen.Add(token))
            {
                merged.Add(token);
            }
        }

        foreach (string token in ParseTokens(incoming))
        {
            if (seen.Add(token))
            {
                merged.Add(token);
            }
        }

        return merged.Count == 0 ? null : string.Join(", ", merged);
    }

    private static string? NormalizeSingle(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
