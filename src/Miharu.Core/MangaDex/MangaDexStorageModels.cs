namespace Miharu.Core.MangaDex;

/// <summary>
/// Offline-first persisted record representing a MangaDex title saved by the user.
/// Strictly isolated from local Library tables.
/// </summary>
public sealed record MangaDexSavedMangaRecord(
    string MangaId,
    string Title,
    string? Author,
    string? Artist,
    string? CoverFileName,
    string? CoverUrl,
    string? Status,
    string? ContentRating,
    int? Year,
    string? Description,
    DateTimeOffset SavedAtUtc,
    DateTimeOffset? LastCheckedAtUtc = null,
    string? LatestChapterId = null,
    string? LatestChapterNumber = null,
    string? LatestChapterTitle = null,
    DateTimeOffset? LatestChapterPublishAtUtc = null,
    int UnreadCount = 0,
    bool AutoDownloadUpdates = false)
{
    public int SafeUnreadCount => Math.Max(0, UnreadCount);

    public MangaDexManga ToMangaDexManga() => new(
        Id: MangaId,
        Title: Title,
        Description: Description,
        Author: Author,
        Artist: Artist,
        Status: Status,
        ContentRating: ContentRating,
        Year: Year,
        CoverFileName: CoverFileName,
        Tags: []);

    public static MangaDexSavedMangaRecord FromManga(
        MangaDexManga manga,
        DateTimeOffset savedAtUtc,
        DateTimeOffset? lastCheckedAtUtc = null,
        string? latestChapterId = null,
        string? latestChapterNumber = null,
        string? latestChapterTitle = null,
        DateTimeOffset? latestChapterPublishAtUtc = null,
        int unreadCount = 0,
        bool autoDownloadUpdates = false)
    {
        ArgumentNullException.ThrowIfNull(manga);
        return new MangaDexSavedMangaRecord(
            MangaId: manga.Id,
            Title: manga.Title,
            Author: manga.Author,
            Artist: manga.Artist,
            CoverFileName: manga.CoverFileName,
            CoverUrl: manga.CoverThumbnailUrl,
            Status: manga.Status,
            ContentRating: manga.ContentRating,
            Year: manga.Year,
            Description: manga.Description,
            SavedAtUtc: savedAtUtc,
            LastCheckedAtUtc: lastCheckedAtUtc,
            LatestChapterId: latestChapterId,
            LatestChapterNumber: latestChapterNumber,
            LatestChapterTitle: latestChapterTitle,
            LatestChapterPublishAtUtc: latestChapterPublishAtUtc,
            UnreadCount: Math.Max(0, unreadCount),
            AutoDownloadUpdates: autoDownloadUpdates);
    }
}

/// <summary>
/// Per-chapter reading progress persisted for MangaDex titles keyed by <c>(MangaId, ChapterId)</c>.
/// </summary>
public sealed record MangaDexReadingProgress(
    string MangaId,
    string ChapterId,
    int LastPageIndex,
    int TotalPages,
    bool IsCompleted,
    DateTimeOffset UpdatedAtUtc)
{
    public double ProgressFraction
    {
        get
        {
            if (IsCompleted)
            {
                return 1.0;
            }

            if (TotalPages <= 0)
            {
                return 0.0;
            }

            return Math.Clamp((double)Math.Max(0, LastPageIndex + 1) / TotalPages, 0.0, 1.0);
        }
    }
}

/// <summary>
/// Cached recent chapter update entry shown in <c>MangaDexView</c>'s <c>Updates</c> tab.
/// </summary>
public sealed record MangaDexUpdateEntry(
    string ChapterId,
    string MangaId,
    string MangaTitle,
    string? MangaCoverUrl,
    string? Volume,
    string? ChapterNumber,
    string? ChapterTitle,
    string TranslatedLanguage,
    string? ScanlationGroup,
    int PageCount,
    string? ExternalUrl,
    DateTimeOffset PublishAtUtc,
    DateTimeOffset CheckedAtUtc)
{
    public bool IsExternalOnly => !string.IsNullOrWhiteSpace(ExternalUrl) && PageCount <= 0;

    public string ShortChapterLabel
    {
        get
        {
            bool hasVol = !string.IsNullOrWhiteSpace(Volume);
            bool hasCh = !string.IsNullOrWhiteSpace(ChapterNumber);

            if (hasVol && hasCh)
            {
                return $"Vol. {Volume!.Trim()} Ch. {ChapterNumber!.Trim()}";
            }

            if (hasCh)
            {
                return $"Ch. {ChapterNumber!.Trim()}";
            }

            if (hasVol)
            {
                return $"Vol. {Volume!.Trim()}";
            }

            return !string.IsNullOrWhiteSpace(ChapterTitle) ? ChapterTitle.Trim() : "Oneshot";
        }
    }

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(ChapterTitle) && (!string.IsNullOrWhiteSpace(Volume) || !string.IsNullOrWhiteSpace(ChapterNumber))
            ? $"{ShortChapterLabel} — {ChapterTitle.Trim()}"
            : ShortChapterLabel;

    public MangaDexChapter ToMangaDexChapter() => new(
        Id: ChapterId,
        MangaId: MangaId,
        Volume: Volume,
        ChapterNumber: ChapterNumber,
        Title: ChapterTitle,
        TranslatedLanguage: TranslatedLanguage,
        ScanlationGroup: ScanlationGroup,
        PageCount: PageCount,
        ExternalUrl: ExternalUrl,
        PublishAtUtc: PublishAtUtc);
}
