using System.Globalization;

namespace Miharu.Core.MangaDex;

/// <summary>
/// Pure, deterministic chapter deduplicator selecting the best single release per logical chapter.
/// </summary>
public static class MangaDexChapterDeduplicator
{
    /// <summary>
    /// Computes the canonical deduplication key for a chapter:
    /// <list type="bullet">
    ///   <item>When <see cref="MangaDexChapter.ChapterNumber"/> is non-empty, groups strictly by normalized
    ///   chapter number (ignoring missing/inconsistent volume metadata across scanlation groups).</item>
    ///   <item>When <see cref="MangaDexChapter.ChapterNumber"/> is blank (oneshots/extras), groups by
    ///   <c>(NormalizedVolume, NormalizedTitle)</c> so distinct extras never collapse together, falling back
    ///   to <c>"oneshot"</c> only when volume, chapter, and title are all blank.</item>
    /// </list>
    /// </summary>
    public static string BuildDeduplicationKey(MangaDexChapter chapter)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        if (!string.IsNullOrWhiteSpace(chapter.ChapterNumber))
        {
            return $"ch:{NormalizeNumber(chapter.ChapterNumber)}";
        }

        string normVol = NormalizeNumber(chapter.Volume);
        string normTitle = NormalizeText(chapter.Title);

        if (normVol.Length == 0 && normTitle.Length == 0)
        {
            return "oneshot";
        }

        return $"extra:v={normVol}|t={normTitle}";
    }

    /// <summary>
    /// Selects the single best release per logical chapter and returns the result sorted
    /// ascending or descending by chapter reading order.
    /// </summary>
    public static IReadOnlyList<MangaDexChapter> Deduplicate(
        IEnumerable<MangaDexChapter> chapters,
        IReadOnlyList<string>? preferredLanguages = null,
        string? preferredScanlationGroup = null,
        bool ascending = true)
    {
        ArgumentNullException.ThrowIfNull(chapters);

        var languageRank = BuildLanguageRankMap(preferredLanguages);
        string? trimmedPreferredGroup = string.IsNullOrWhiteSpace(preferredScanlationGroup)
            ? null
            : preferredScanlationGroup.Trim();

        var bestByKey = new Dictionary<string, MangaDexChapter>(StringComparer.Ordinal);

        foreach (MangaDexChapter candidate in chapters)
        {
            if (candidate is null)
            {
                continue;
            }

            string key = BuildDeduplicationKey(candidate);
            if (!bestByKey.TryGetValue(key, out MangaDexChapter? existing) ||
                IsBetterCandidate(candidate, existing, languageRank, trimmedPreferredGroup))
            {
                bestByKey[key] = candidate;
            }
        }

        List<MangaDexChapter> ordered = [.. bestByKey.Values];
        ordered.Sort((a, b) => CompareReadingOrder(a, b, ascending));
        return ordered;
    }

    /// <summary>
    /// Compares two chapters by logical reading order (chapter number, publish timestamp, then ID).
    /// </summary>
    public static int CompareReadingOrder(MangaDexChapter a, MangaDexChapter b, bool ascending = true)
    {
        int cmp = a.SortOrderNumber.CompareTo(b.SortOrderNumber);
        if (cmp == 0)
        {
            cmp = a.PublishAtUtc.CompareTo(b.PublishAtUtc);
        }

        if (cmp == 0)
        {
            cmp = string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        }

        return ascending ? cmp : -cmp;
    }

    /// <summary>
    /// Counts how many deduplicated chapters do not have <c>IsCompleted = true</c> in <paramref name="progressByChapterId"/>.
    /// Never returns a negative value.
    /// </summary>
    public static int CountUnreadDeduplicatedChapters(
        IEnumerable<MangaDexChapter> chapters,
        IReadOnlyDictionary<string, MangaDexReadingProgress> progressByChapterId,
        IReadOnlyList<string>? preferredLanguages = null)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(progressByChapterId);

        // If any release of the logical chapter is already marked completed, count the logical chapter as read.
        var completedLogicalKeys = new HashSet<string>(StringComparer.Ordinal);
        var deduped = Deduplicate(chapters, preferredLanguages, preferredScanlationGroup: null, ascending: true);

        foreach (MangaDexChapter ch in chapters)
        {
            if (ch is not null &&
                progressByChapterId.TryGetValue(ch.Id, out MangaDexReadingProgress? prog) &&
                prog.IsCompleted)
            {
                completedLogicalKeys.Add(BuildDeduplicationKey(ch));
            }
        }

        int unread = 0;
        foreach (MangaDexChapter ch in deduped)
        {
            if (!completedLogicalKeys.Contains(BuildDeduplicationKey(ch)))
            {
                unread++;
            }
        }

        return Math.Max(0, unread);
    }

    private static bool IsBetterCandidate(
        MangaDexChapter candidate,
        MangaDexChapter existing,
        Dictionary<string, int> languageRank,
        string? preferredGroup)
    {
        // 1. Configured language preference order (lower rank wins).
        int candLang = GetLanguageRank(candidate.TranslatedLanguage, languageRank);
        int existLang = GetLanguageRank(existing.TranslatedLanguage, languageRank);
        if (candLang != existLang)
        {
            return candLang < existLang;
        }

        // 2. Non-External beats External.
        if (candidate.IsExternalOnly != existing.IsExternalOnly)
        {
            return !candidate.IsExternalOnly;
        }

        // 3. Preferred scanlation group (when explicitly selected).
        if (preferredGroup is not null)
        {
            bool candGroup = string.Equals(candidate.ScanlationGroup?.Trim(), preferredGroup, StringComparison.OrdinalIgnoreCase);
            bool existGroup = string.Equals(existing.ScanlationGroup?.Trim(), preferredGroup, StringComparison.OrdinalIgnoreCase);
            if (candGroup != existGroup)
            {
                return candGroup;
            }
        }

        // 4. Higher PageCount beats fewer/0 pages.
        if (candidate.PageCount != existing.PageCount)
        {
            return candidate.PageCount > existing.PageCount;
        }

        // 5. Newest PublishAtUtc beats older upload.
        int timeCmp = candidate.PublishAtUtc.CompareTo(existing.PublishAtUtc);
        if (timeCmp != 0)
        {
            return timeCmp > 0;
        }

        // 6. Deterministic tie-breaker on Id.
        return string.Compare(candidate.Id, existing.Id, StringComparison.Ordinal) < 0;
    }

    private static Dictionary<string, int> BuildLanguageRankMap(IReadOnlyList<string>? preferredLanguages)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (preferredLanguages is null)
        {
            return map;
        }

        int rank = 0;
        foreach (string raw in preferredLanguages)
        {
            string normalized = MangaDexLanguage.NormalizeCode(raw);
            if (normalized.Length > 0 && !map.ContainsKey(normalized))
            {
                map[normalized] = rank++;
            }
        }

        return map;
    }

    private static int GetLanguageRank(string? code, Dictionary<string, int> rankMap)
    {
        if (rankMap.Count == 0)
        {
            return 0;
        }

        string normalized = MangaDexLanguage.NormalizeCode(code);
        return rankMap.TryGetValue(normalized, out int rank) ? rank : int.MaxValue;
    }

    private static string NormalizeNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim();
        if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value))
        {
            return value.ToString("0.############################", CultureInfo.InvariantCulture);
        }

        return trimmed.ToLowerInvariant();
    }

    private static string NormalizeText(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim().ToLowerInvariant();
}
