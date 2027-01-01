using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Miharu.Core.MangaDex;

namespace Miharu.Infrastructure.MangaDex;

/// <summary>
/// Polite, rate-limited, zero-reflection MangaDex REST API v5 client (<c>https://api.mangadex.org</c>).
/// Enforces <c>User-Agent: Miharu/0.7.0</c>, <c>&lt;= 4 req/s</c> general pacing, dedicated
/// <c>/at-home/server</c> pacing, and <c>429 Retry-After</c> backoff.
/// </summary>
public sealed class MangaDexApiClient : IMangaDexApiClient, IDisposable
{
    public const string ApiBaseUrl = "https://api.mangadex.org";
    public static string UserAgent { get; } = ResolveUserAgent();

    private static string ResolveUserAgent()
    {
        string? info = typeof(MangaDexApiClient).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIndex = info.IndexOf('+');
            string clean = (plusIndex > 0 ? info[..plusIndex] : info).TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return $"Miharu/{clean}";
            }
        }

        return "Miharu/0.7.0";
    }

    private const int GeneralMinIntervalMs = 260;
    private const int AtHomeMinIntervalMs = 1600;
    private const int MaxRateLimitRetries = 2;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly SemaphoreSlim _generalRateGate = new(1, 1);
    private readonly SemaphoreSlim _atHomeRateGate = new(1, 1);
    private readonly SemaphoreSlim _tagCacheGate = new(1, 1);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IReadOnlyList<MangaDexTag>? _tagCache;
    private long _lastGeneralRequestMs = -GeneralMinIntervalMs;
    private long _lastAtHomeRequestMs = -AtHomeMinIntervalMs;
    private bool _disposed;

    public MangaDexApiClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            _ownsHttpClient = true;
        }
    }

    public async Task<MangaDexPagedResult<MangaDexManga>> GetLatestMangaAsync(
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        string url = BuildMangaQueryUrl(
            orderKey: "latestUploadedChapter",
            orderDirection: "desc",
            requireAvailableChapters: true,
            titleQuery: null,
            statusFilter: null,
            languages: languages,
            contentRatings: contentRatings,
            limit: limit,
            offset: offset);

        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaList(json);
    }

    public async Task<MangaDexPagedResult<MangaDexManga>> GetPopularMangaAsync(
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        string url = BuildMangaQueryUrl(
            orderKey: "followedCount",
            orderDirection: "desc",
            requireAvailableChapters: true,
            titleQuery: null,
            statusFilter: null,
            languages: languages,
            contentRatings: contentRatings,
            limit: limit,
            offset: offset);

        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaList(json);
    }

    public async Task<MangaDexPagedResult<MangaDexManga>> SearchMangaAsync(
        string query,
        string? statusFilter,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        string trimmedQuery = query?.Trim() ?? string.Empty;
        string orderKey = string.IsNullOrWhiteSpace(trimmedQuery) ? "followedCount" : "relevance";

        string url = BuildMangaQueryUrl(
            orderKey: orderKey,
            orderDirection: "desc",
            requireAvailableChapters: false,
            titleQuery: trimmedQuery,
            statusFilter: statusFilter,
            languages: languages,
            contentRatings: contentRatings,
            limit: limit,
            offset: offset);

        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaList(json);
    }

    public async Task<IReadOnlyList<MangaDexTag>> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        if (_tagCache is { Count: > 0 } cached)
        {
            return cached;
        }

        await _tagCacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_tagCache is { Count: > 0 } existing)
            {
                return existing;
            }

            string url = $"{ApiBaseUrl}/manga/tag";
            string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<MangaDexTag> parsed = MangaDexJsonParser.ParseTagList(json);
            if (parsed.Count > 0)
            {
                _tagCache = parsed;
            }

            return parsed;
        }
        finally
        {
            _tagCacheGate.Release();
        }
    }

    public async Task<MangaDexPagedResult<MangaDexManga>> BrowseMangaAsync(
        MangaDexBrowseQuery query,
        int limit = 24,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        string url = BuildBrowseQueryUrl(query, limit, offset);
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaList(json);
    }

    public async Task<IReadOnlyList<MangaDexManga>> GetMangaByIdsAsync(
        IReadOnlyList<string> mangaIds,
        IReadOnlyList<string> contentRatings,
        CancellationToken cancellationToken = default)
    {
        if (mangaIds is null || mangaIds.Count == 0)
        {
            return [];
        }

        string url = BuildBatchIdsQueryUrl(mangaIds, contentRatings);
        if (url.Length == 0)
        {
            return [];
        }

        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaList(json).Items;
    }

    public async Task<MangaDexMangaStatistics?> GetMangaStatisticsAsync(
        string mangaId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);
        string safeId = Uri.EscapeDataString(mangaId.Trim());
        string url = $"{ApiBaseUrl}/statistics/manga/{safeId}";
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaStatistics(json, mangaId.Trim());
    }

    public async Task<IReadOnlyList<MangaDexCoverArt>> GetMangaCoversAsync(
        string mangaId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);
        string url = BuildCoversQueryUrl(mangaId, limit);
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseCoverList(json, mangaId.Trim());
    }

    public async Task<MangaDexManga> GetRandomMangaAsync(
        IReadOnlyList<string> contentRatings,
        IReadOnlyList<string>? includedTagIds = null,
        IReadOnlyList<string>? excludedTagIds = null,
        CancellationToken cancellationToken = default)
    {
        string url = BuildRandomQueryUrl(contentRatings, includedTagIds, excludedTagIds);
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaDetail(json);
    }

    public async Task<MangaDexManga> GetMangaDetailAsync(
        string mangaId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);
        string safeId = Uri.EscapeDataString(mangaId.Trim());
        string url = $"{ApiBaseUrl}/manga/{safeId}?includes[]=cover_art&includes[]=author&includes[]=artist";
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseMangaDetail(json);
    }

    public async Task<MangaDexPagedResult<MangaDexChapter>> GetMangaChaptersAsync(
        string mangaId,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        bool ascending = false,
        int limit = 100,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);

        int clampedLimit = Math.Clamp(limit, 1, 500);
        int clampedOffset = Math.Max(0, offset);
        string safeId = Uri.EscapeDataString(mangaId.Trim());
        string dir = ascending ? "asc" : "desc";

        var sb = new StringBuilder(256);
        sb.Append(ApiBaseUrl).Append("/manga/").Append(safeId).Append("/feed?");
        sb.Append("limit=").Append(clampedLimit.ToString(CultureInfo.InvariantCulture));
        sb.Append("&offset=").Append(clampedOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("&order[volume]=").Append(dir);
        sb.Append("&order[chapter]=").Append(dir);
        sb.Append("&includes[]=scanlation_group");
        sb.Append("&includeFuturePublishAt=0&includeEmptyPages=0");

        AppendQueryArray(sb, "translatedLanguage[]", languages);
        AppendQueryArray(sb, "contentRating[]", MangaDexContentRating.SanitizeRatings(contentRatings));

        string json = await GetJsonAsync(sb.ToString(), isAtHome: false, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseChapterFeed(json, mangaId.Trim());
    }

    public async Task<IReadOnlyList<MangaDexChapter>> GetAllReadableChaptersAsync(
        string mangaId,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);

        var allReadable = new List<MangaDexChapter>();
        const int pageSize = 200;
        const int maxPages = 15; // Up to 3,000 chapters safely bounded
        int offset = 0;

        for (int page = 0; page < maxPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MangaDexPagedResult<MangaDexChapter> batch = await GetMangaChaptersAsync(
                mangaId: mangaId,
                languages: languages,
                contentRatings: contentRatings,
                ascending: true,
                limit: pageSize,
                offset: offset,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            foreach (MangaDexChapter chapter in batch.Items)
            {
                if (!chapter.IsExternalOnly)
                {
                    allReadable.Add(chapter);
                }
            }

            if (!batch.HasMore || batch.Items.Count == 0)
            {
                break;
            }

            offset += batch.Items.Count;
        }

        return allReadable;
    }

    public async Task<MangaDexChapterMetadataResult> GetChapterWithMangaAsync(
        string chapterId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chapterId);
        string safeId = Uri.EscapeDataString(chapterId.Trim());
        string url = $"{ApiBaseUrl}/chapter/{safeId}?includes[]=manga&includes[]=scanlation_group";
        string json = await GetJsonAsync(url, isAtHome: false, cancellationToken).ConfigureAwait(false);

        (MangaDexChapter chapter, string? mangaId) = MangaDexJsonParser.ParseSingleChapter(json);
        MangaDexManga? manga = null;

        if (!string.IsNullOrWhiteSpace(mangaId))
        {
            manga = await GetMangaDetailAsync(mangaId, cancellationToken).ConfigureAwait(false);
        }

        return new MangaDexChapterMetadataResult(chapter, manga);
    }

    public async Task<MangaDexAtHomeServer> GetAtHomeServerAsync(
        string chapterId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chapterId);
        string safeId = Uri.EscapeDataString(chapterId.Trim());
        string url = $"{ApiBaseUrl}/at-home/server/{safeId}";
        string json = await GetJsonAsync(url, isAtHome: true, cancellationToken).ConfigureAwait(false);
        return MangaDexJsonParser.ParseAtHomeServer(json);
    }

    public static string BuildBrowseQueryUrl(MangaDexBrowseQuery query, int limit = 24, int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(query);
        int clampedLimit = Math.Clamp(limit, 1, 100);
        int clampedOffset = Math.Max(0, offset);

        string? trimmedQuery = string.IsNullOrWhiteSpace(query.TitleQuery) ? null : query.TitleQuery.Trim();
        bool hasQuery = trimmedQuery is not null;
        string orderKey = query.SortField.ToApiOrderKey(hasQuery);
        string orderDir = query.SortDirection == Core.Models.SortDirection.Ascending ? "asc" : "desc";

        var sb = new StringBuilder(400);
        sb.Append(ApiBaseUrl).Append("/manga?");
        sb.Append("limit=").Append(clampedLimit.ToString(CultureInfo.InvariantCulture));
        sb.Append("&offset=").Append(clampedOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("&order[").Append(orderKey).Append("]=").Append(orderDir);
        sb.Append("&includes[]=cover_art&includes[]=author&includes[]=artist");

        if (query.RequireAvailableChapters)
        {
            sb.Append("&hasAvailableChapters=true");
        }

        if (trimmedQuery is not null)
        {
            sb.Append("&title=").Append(Uri.EscapeDataString(trimmedQuery));
        }

        if (query.HasNormalizedStatus)
        {
            sb.Append("&status[]=").Append(Uri.EscapeDataString(query.Status!.Trim().ToLowerInvariant()));
        }

        if (query.HasNormalizedDemographic)
        {
            sb.Append("&publicationDemographic[]=").Append(Uri.EscapeDataString(query.PublicationDemographic!.Trim().ToLowerInvariant()));
        }

        if (!string.IsNullOrWhiteSpace(query.AuthorId))
        {
            sb.Append("&authors[]=").Append(Uri.EscapeDataString(query.AuthorId.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(query.ArtistId))
        {
            sb.Append("&artists[]=").Append(Uri.EscapeDataString(query.ArtistId.Trim()));
        }

        if (query.SafeIncludedTags.Count > 0)
        {
            sb.Append("&includedTagsMode=AND");
            AppendQueryArray(sb, "includedTags[]", query.SafeIncludedTags.Select(static t => t.Id).ToArray());
        }

        if (query.SafeExcludedTags.Count > 0)
        {
            sb.Append("&excludedTagsMode=OR");
            AppendQueryArray(sb, "excludedTags[]", query.SafeExcludedTags.Select(static t => t.Id).ToArray());
        }

        AppendQueryArray(sb, "availableTranslatedLanguage[]", query.SafeLanguages);
        AppendQueryArray(sb, "contentRating[]", MangaDexContentRating.SanitizeRatings(query.SafeContentRatings));

        return sb.ToString();
    }

    public static string BuildBatchIdsQueryUrl(IReadOnlyList<string> mangaIds, IReadOnlyList<string> contentRatings)
    {
        var distinct = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string id in mangaIds)
        {
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id.Trim()))
            {
                distinct.Add(id.Trim());
                if (distinct.Count >= 100)
                {
                    break;
                }
            }
        }

        if (distinct.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(256);
        sb.Append(ApiBaseUrl).Append("/manga?");
        sb.Append("limit=").Append(distinct.Count.ToString(CultureInfo.InvariantCulture));
        sb.Append("&includes[]=cover_art&includes[]=author&includes[]=artist");
        AppendQueryArray(sb, "ids[]", distinct);
        // Do NOT pass hasAvailableChapters=true for Related Manga batches; still respect configured content ratings.
        AppendQueryArray(sb, "contentRating[]", MangaDexContentRating.SanitizeRatings(contentRatings));
        return sb.ToString();
    }

    public static string BuildCoversQueryUrl(string mangaId, int limit = 100)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);
        int clampedLimit = Math.Clamp(limit, 1, 100);
        return $"{ApiBaseUrl}/cover?manga[]={Uri.EscapeDataString(mangaId.Trim())}&limit={clampedLimit.ToString(CultureInfo.InvariantCulture)}&order[volume]=asc";
    }

    public static string BuildRandomQueryUrl(
        IReadOnlyList<string> contentRatings,
        IReadOnlyList<string>? includedTagIds = null,
        IReadOnlyList<string>? excludedTagIds = null)
    {
        var sb = new StringBuilder(256);
        sb.Append(ApiBaseUrl).Append("/manga/random?includes[]=cover_art&includes[]=author&includes[]=artist");
        AppendQueryArray(sb, "contentRating[]", MangaDexContentRating.SanitizeRatings(contentRatings));

        if (includedTagIds is { Count: > 0 })
        {
            sb.Append("&includedTagsMode=AND");
            AppendQueryArray(sb, "includedTags[]", includedTagIds);
        }

        if (excludedTagIds is { Count: > 0 })
        {
            sb.Append("&excludedTagsMode=OR");
            AppendQueryArray(sb, "excludedTags[]", excludedTagIds);
        }

        return sb.ToString();
    }

    private static string BuildMangaQueryUrl(
        string orderKey,
        string orderDirection,
        bool requireAvailableChapters,
        string? titleQuery,
        string? statusFilter,
        IReadOnlyList<string> languages,
        IReadOnlyList<string> contentRatings,
        int limit,
        int offset)
    {
        int clampedLimit = Math.Clamp(limit, 1, 100);
        int clampedOffset = Math.Max(0, offset);

        var sb = new StringBuilder(320);
        sb.Append(ApiBaseUrl).Append("/manga?");
        sb.Append("limit=").Append(clampedLimit.ToString(CultureInfo.InvariantCulture));
        sb.Append("&offset=").Append(clampedOffset.ToString(CultureInfo.InvariantCulture));
        sb.Append("&order[").Append(orderKey).Append("]=").Append(orderDirection);
        sb.Append("&includes[]=cover_art&includes[]=author&includes[]=artist");

        if (requireAvailableChapters)
        {
            sb.Append("&hasAvailableChapters=true");
        }

        if (!string.IsNullOrWhiteSpace(titleQuery))
        {
            sb.Append("&title=").Append(Uri.EscapeDataString(titleQuery.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(statusFilter) &&
            !string.Equals(statusFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            sb.Append("&status[]=").Append(Uri.EscapeDataString(statusFilter.Trim().ToLowerInvariant()));
        }

        AppendQueryArray(sb, "availableTranslatedLanguage[]", languages);
        AppendQueryArray(sb, "contentRating[]", MangaDexContentRating.SanitizeRatings(contentRatings));

        return sb.ToString();
    }

    private static void AppendQueryArray(StringBuilder sb, string key, IReadOnlyList<string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return;
        }

        foreach (string val in values)
        {
            if (!string.IsNullOrWhiteSpace(val))
            {
                sb.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(val.Trim()));
            }
        }
    }

    private async Task<string> GetJsonAsync(string url, bool isAtHome, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt <= MaxRateLimitRetries; attempt++)
        {
            await WaitForRateLimitAsync(isAtHome, cancellationToken).ConfigureAwait(false);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRateLimitRetries)
            {
                TimeSpan delay = ResolveRetryAfterDelay(response, attempt);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"MangaDex API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    null,
                    response.StatusCode);
            }

            return payload;
        }

        throw new HttpRequestException("MangaDex API rate limit exceeded. Please try again shortly.", null, HttpStatusCode.TooManyRequests);
    }

    private async Task WaitForRateLimitAsync(bool isAtHome, CancellationToken cancellationToken)
    {
        if (isAtHome)
        {
            await _atHomeRateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                long elapsed = _clock.ElapsedMilliseconds - _lastAtHomeRequestMs;
                if (elapsed < AtHomeMinIntervalMs)
                {
                    await Task.Delay((int)(AtHomeMinIntervalMs - elapsed), cancellationToken).ConfigureAwait(false);
                }

                _lastAtHomeRequestMs = _clock.ElapsedMilliseconds;
            }
            finally
            {
                _atHomeRateGate.Release();
            }

            return;
        }

        await _generalRateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long elapsed = _clock.ElapsedMilliseconds - _lastGeneralRequestMs;
            if (elapsed < GeneralMinIntervalMs)
            {
                await Task.Delay((int)(GeneralMinIntervalMs - elapsed), cancellationToken).ConfigureAwait(false);
            }

            _lastGeneralRequestMs = _clock.ElapsedMilliseconds;
        }
        finally
        {
            _generalRateGate.Release();
        }
    }

    private static TimeSpan ResolveRetryAfterDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta > TimeSpan.FromSeconds(15) ? TimeSpan.FromSeconds(15) : delta;
        }

        if (response.Headers.TryGetValues("X-RateLimit-Retry-After", out IEnumerable<string>? values))
        {
            string? raw = values.FirstOrDefault();
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
            {
                TimeSpan diff = DateTimeOffset.FromUnixTimeSeconds(unixSeconds) - DateTimeOffset.UtcNow;
                if (diff > TimeSpan.Zero)
                {
                    return diff > TimeSpan.FromSeconds(15) ? TimeSpan.FromSeconds(15) : diff;
                }
            }
        }

        return TimeSpan.FromSeconds(2 * (attempt + 1));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _generalRateGate.Dispose();
        _atHomeRateGate.Dispose();
        _tagCacheGate.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
