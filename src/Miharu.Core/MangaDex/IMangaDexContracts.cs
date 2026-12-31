namespace Miharu.Core.MangaDex;

/// <summary>
/// Pure REST API v5 contract for MangaDex (<c>https://api.mangadex.org</c>).
/// </summary>
public interface IMangaDexApiClient
{
    Task<MangaDexPagedResult<MangaDexManga>> GetLatestMangaAsync(
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<MangaDexPagedResult<MangaDexManga>> GetPopularMangaAsync(
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<MangaDexPagedResult<MangaDexManga>> SearchMangaAsync(
        string query,
        string? statusFilter,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MangaDexTag>> GetTagsAsync(
        CancellationToken cancellationToken = default);

    Task<MangaDexPagedResult<MangaDexManga>> BrowseMangaAsync(
        MangaDexBrowseQuery query,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MangaDexManga>> GetMangaByIdsAsync(
        IReadOnlyList<string> mangaIds,
        IReadOnlyList<string> contentRatings,
        CancellationToken cancellationToken = default);

    Task<MangaDexMangaStatistics?> GetMangaStatisticsAsync(
        string mangaId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MangaDexCoverArt>> GetMangaCoversAsync(
        string mangaId,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<MangaDexManga> GetRandomMangaAsync(
        IReadOnlyList<string> contentRatings,
        IReadOnlyList<string>? includedTagIds = null,
        IReadOnlyList<string>? excludedTagIds = null,
        CancellationToken cancellationToken = default);

    Task<MangaDexManga> GetMangaDetailAsync(
        string mangaId,
        CancellationToken cancellationToken = default);

    Task<MangaDexPagedResult<MangaDexChapter>> GetMangaChaptersAsync(
        string mangaId,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        bool ascending = false,
        int limit = 100,
        int offset = 0,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Paginates through the manga's chapter feed and returns all readable (non-external) chapters
    /// in ascending reading order for batch downloading or <c>/title/{id}</c> URL expansion.
    /// </summary>
    Task<IReadOnlyList<MangaDexChapter>> GetAllReadableChaptersAsync(
        string mangaId,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        CancellationToken cancellationToken = default);

    Task<MangaDexChapterMetadataResult> GetChapterWithMangaAsync(
        string chapterId,
        CancellationToken cancellationToken = default);

    Task<MangaDexAtHomeServer> GetAtHomeServerAsync(
        string chapterId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure HTTP image client contract for MangaDex cover art and MangaDex@Home chapter pages.
/// </summary>
public interface IMangaDexImageClient
{
    Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default);

    Task<long> DownloadImageToFileAsync(
        string imageUrl,
        string destinationPath,
        Action<long>? onBytesReceived = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure offline-first persistence contract for saved MangaDex titles, per-chapter reading progress,
/// and cached chapter updates. Strictly isolated from local Library tables.
/// </summary>
public interface IMangaDexStorageRepository
{
    Task<IReadOnlyList<MangaDexSavedMangaRecord>> GetSavedMangaAsync(CancellationToken cancellationToken = default);

    Task<MangaDexSavedMangaRecord?> GetSavedMangaByIdAsync(string mangaId, CancellationToken cancellationToken = default);

    Task<IReadOnlySet<string>> GetSavedMangaIdsAsync(CancellationToken cancellationToken = default);

    Task<bool> IsMangaSavedAsync(string mangaId, CancellationToken cancellationToken = default);

    Task SaveMangaAsync(MangaDexSavedMangaRecord record, CancellationToken cancellationToken = default);

    Task UpdateSavedMangaCheckStateAsync(
        string mangaId,
        DateTimeOffset lastCheckedAtUtc,
        string? latestChapterId,
        string? latestChapterNumber,
        string? latestChapterTitle,
        DateTimeOffset? latestChapterPublishAtUtc,
        int unreadCount,
        CancellationToken cancellationToken = default);

    Task UpdateSavedMangaUnreadCountAsync(string mangaId, int unreadCount, CancellationToken cancellationToken = default);

    Task SetMangaAutoDownloadAsync(string mangaId, bool enabled, CancellationToken cancellationToken = default);

    Task UnsaveMangaAsync(string mangaId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, MangaDexReadingProgress>> GetReadingProgressForMangaAsync(
        string mangaId,
        CancellationToken cancellationToken = default);

    Task<MangaDexReadingProgress?> GetChapterProgressAsync(
        string mangaId,
        string chapterId,
        CancellationToken cancellationToken = default);

    Task<MangaDexReadingProgress?> GetLatestReadingProgressAsync(
        string mangaId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Upserts chapter reading progress from Reader page turns while keeping <c>IsCompleted = 1</c>
    /// sticky once completed unless explicitly cleared via <see cref="SetChaptersCompletedAsync"/>.
    /// </summary>
    Task UpsertReadingProgressAsync(MangaDexReadingProgress progress, CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly marks one or more chapters completed or unread in a single batched transaction.
    /// </summary>
    Task SetChaptersCompletedAsync(
        string mangaId,
        IReadOnlyList<(string ChapterId, int TotalPages)> chapters,
        bool isCompleted,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MangaDexUpdateEntry>> GetRecentUpdatesAsync(
        int limit = 150,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<string>> GetUpdateChapterIdsForMangaAsync(
        string mangaId,
        CancellationToken cancellationToken = default);

    Task ReplaceUpdatesForMangaAsync(
        string mangaId,
        IReadOnlyList<MangaDexUpdateEntry> entries,
        CancellationToken cancellationToken = default);
}
