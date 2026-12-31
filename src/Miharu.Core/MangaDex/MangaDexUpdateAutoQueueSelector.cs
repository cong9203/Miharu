namespace Miharu.Core.MangaDex;

/// <summary>
/// Pure, deterministic selector determining which MangaDex chapter updates should be
/// queued for download without duplicating multi-group releases, completed logical chapters,
/// external-only links, or historical backlog items.
/// </summary>
public static class MangaDexUpdateAutoQueueSelector
{
    public static IReadOnlyList<MangaDexChapter> SelectDownloadableChapters(
        IEnumerable<MangaDexChapter> chapters,
        IReadOnlyDictionary<string, MangaDexReadingProgress> progressByChapterId,
        IReadOnlyList<string>? preferredLanguages,
        Func<string, bool> isAlreadyInQueueOrCompleted,
        bool onlyNewlyDiscovered = false,
        IReadOnlySet<string>? previousCachedChapterIds = null,
        DateTimeOffset? firstCheckBaselineUtc = null)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(progressByChapterId);
        ArgumentNullException.ThrowIfNull(isAlreadyInQueueOrCompleted);

        var chapterList = chapters as IReadOnlyList<MangaDexChapter> ?? [.. chapters];
        if (chapterList.Count == 0)
        {
            return [];
        }

        // If any release of a logical chapter is already completed, skip the whole logical chapter.
        var completedLogicalKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (MangaDexChapter ch in chapterList)
        {
            if (ch is not null &&
                !string.IsNullOrWhiteSpace(ch.Id) &&
                progressByChapterId.TryGetValue(ch.Id, out MangaDexReadingProgress? prog) &&
                prog.IsCompleted)
            {
                completedLogicalKeys.Add(MangaDexChapterDeduplicator.BuildDeduplicationKey(ch));
            }
        }

        IReadOnlyList<MangaDexChapter> deduplicated = MangaDexChapterDeduplicator.Deduplicate(
            chapterList,
            preferredLanguages,
            preferredScanlationGroup: null,
            ascending: true);

        var selected = new List<MangaDexChapter>(deduplicated.Count);
        foreach (MangaDexChapter ch in deduplicated)
        {
            if (string.IsNullOrWhiteSpace(ch.Id) || ch.IsExternalOnly)
            {
                continue;
            }

            string logicalKey = MangaDexChapterDeduplicator.BuildDeduplicationKey(ch);
            if (completedLogicalKeys.Contains(logicalKey))
            {
                continue;
            }

            if (isAlreadyInQueueOrCompleted(ch.Id))
            {
                continue;
            }

            if (onlyNewlyDiscovered)
            {
                if (firstCheckBaselineUtc.HasValue)
                {
                    if (ch.PublishAtUtc <= firstCheckBaselineUtc.Value)
                    {
                        continue;
                    }
                }
                else if (previousCachedChapterIds is not null && previousCachedChapterIds.Contains(ch.Id))
                {
                    continue;
                }
            }

            selected.Add(ch);
        }

        return selected;
    }
}
