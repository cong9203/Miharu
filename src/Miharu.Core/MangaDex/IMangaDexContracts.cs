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
