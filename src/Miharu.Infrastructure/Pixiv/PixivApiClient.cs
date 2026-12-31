using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Dedicated Pixiv App API v1/v2 and Web AJAX Tag Info client with automatic Bearer token injection,
/// single 401 refresh-retry, and age-rating filtering (All, All-age for Rankings, and R-18).
/// </summary>
public sealed class PixivApiClient : IPixivApiClient, IDisposable
{
    private readonly IPixivAuthService _authService;
    private readonly HttpClient _appHttpClient;
    private readonly HttpClient _webHttpClient;
    private readonly bool _ownsAppHttpClient;
    private readonly bool _ownsWebHttpClient;
    private bool _disposed;

    public PixivApiClient(
        IPixivAuthService authService,
        HttpClient? appHttpClient = null,
        HttpClient? webHttpClient = null)
    {
        ArgumentNullException.ThrowIfNull(authService);

        _authService = authService;
        _ownsAppHttpClient = appHttpClient is null;
        _ownsWebHttpClient = webHttpClient is null;
        _appHttpClient = appHttpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        _webHttpClient = webHttpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<PixivArtworkPageResult> GetFollowingArtworksAsync(
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v2/illust/follow?restrict=public";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtworkListResponse(json);
    }

    public async Task<PixivArtworkPageResult> GetRecommendedArtworksAsync(
        PixivAgeFilter? ageFilter = null,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v1/illust/recommended?content_type=illust&include_ranking_illusts=false&filter=for_ios";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        PixivArtworkPageResult result = PixivJsonParser.ParseArtworkListResponse(json);

        // /v1/illust/recommended does not expose a separate R-18 mode parameter; apply client-side
        // filtering via x_restrict when R-18 (or All-age) is requested explicitly.
        IReadOnlyList<PixivArtwork> filtered = ageFilter.HasValue
            ? FilterByAge(result.Artworks, ageFilter.Value)
            : result.Artworks;

        return new PixivArtworkPageResult(filtered, result.NextUrl);
    }

    public async Task<PixivArtworkPageResult> GetRankingsAsync(
        PixivAgeFilter ageFilter,
        PixivRankingPeriod period,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v1/illust/ranking?mode={PixivRankingModeMapper.ToApiMode(ageFilter, period)}&filter=for_ios";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        PixivArtworkPageResult result = PixivJsonParser.ParseArtworkListResponse(json);

        // Enforce age filter consistency client-side as well.
        IReadOnlyList<PixivArtwork> filtered = FilterByAge(result.Artworks, ageFilter);
        return new PixivArtworkPageResult(filtered, result.NextUrl);
    }

    public async Task<PixivArtworkPageResult> SearchArtworksAsync(
        string query,
        PixivSearchScope scope,
        PixivAgeFilter? ageFilter = null,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url;
        if (!string.IsNullOrWhiteSpace(nextUrl))
        {
            url = nextUrl;
        }
        else
        {
            string effectiveWord = BuildSearchWord(query, ageFilter);
            string searchTarget = scope == PixivSearchScope.Title
                ? "title_and_caption"
                : "partial_match_for_tags";

            url = $"{PixivApiConstants.AppApiBaseUrl}/v1/search/illust?word={Uri.EscapeDataString(effectiveWord)}&search_target={searchTarget}&sort=date_desc&filter=for_ios";
        }

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        PixivArtworkPageResult parsed = PixivJsonParser.ParseArtworkListResponse(json);

        // When ageFilter is null (All), keep both SFW and R-18 artworks.
        // When specified, enforce x_restrict == 0 for All-age and x_restrict > 0 for R-18.
        IReadOnlyList<PixivArtwork> filtered = ageFilter.HasValue
            ? FilterByAge(parsed.Artworks, ageFilter.Value)
            : parsed.Artworks;

        return new PixivArtworkPageResult(filtered, parsed.NextUrl);
    }

    public async Task<PixivArtistSearchResult> SearchArtistsAsync(
        string query,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v1/search/user?word={Uri.EscapeDataString(query.Trim())}&filter=for_ios";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtistSearchResponse(json);
    }

    public async Task<PixivArtwork> GetArtworkDetailAsync(
        long artworkId,
        CancellationToken cancellationToken = default)
    {
        string url = $"{PixivApiConstants.AppApiBaseUrl}/v1/illust/detail?illust_id={artworkId.ToString(CultureInfo.InvariantCulture)}";
        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtworkDetailResponse(json);
    }

    public async Task<PixivArtworkPageResult> GetRelatedArtworksAsync(
        long artworkId,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v2/illust/related?illust_id={artworkId.ToString(CultureInfo.InvariantCulture)}&filter=for_ios";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtworkListResponse(json);
    }

    public async Task<PixivArtistProfile> GetArtistProfileAsync(
        long artistId,
        CancellationToken cancellationToken = default)
    {
        string url = $"{PixivApiConstants.AppApiBaseUrl}/v1/user/detail?user_id={artistId.ToString(CultureInfo.InvariantCulture)}&filter=for_ios";
        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtistProfileResponse(json);
    }

    public async Task<PixivArtworkPageResult> GetArtistArtworksAsync(
        long artistId,
        string? nextUrl = null,
        CancellationToken cancellationToken = default)
    {
        string url = !string.IsNullOrWhiteSpace(nextUrl)
            ? nextUrl
            : $"{PixivApiConstants.AppApiBaseUrl}/v1/user/illusts?user_id={artistId.ToString(CultureInfo.InvariantCulture)}&filter=for_ios";

        string json = await GetAuthenticatedAppJsonAsync(url, cancellationToken).ConfigureAwait(false);
        return PixivJsonParser.ParseArtworkListResponse(json);
    }

    public async Task<PixivTagInfo> GetTagInfoAsync(
        string tagName,
        PixivAgeFilter? ageFilter = null,
        CancellationToken cancellationToken = default)
    {
        string trimmed = tagName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new PixivTagInfo(string.Empty, null, null, null, null);
        }

        string encodedTag = Uri.EscapeDataString(trimmed);
        string mode = ageFilter == PixivAgeFilter.R18 ? "r18" : "all";

        string tagUrl = $"{PixivApiConstants.WebBaseUrl}/ajax/search/tags/{encodedTag}?lang=en";
        string artworksUrl = $"{PixivApiConstants.WebBaseUrl}/ajax/search/artworks/{encodedTag}?word={encodedTag}&mode={mode}&p=1&lang=en";

        Task<string?> tagTask = TryGetPublicWebJsonAsync(tagUrl, cancellationToken);
        Task<string?> artworksTask = TryGetPublicWebJsonAsync(artworksUrl, cancellationToken);

        await Task.WhenAll(tagTask, artworksTask).ConfigureAwait(false);

        return PixivJsonParser.ParseTagAjaxResponse(trimmed, tagTask.Result, artworksTask.Result);
    }

    public static string BuildSearchWord(string query, PixivAgeFilter? ageFilter)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        if (ageFilter == PixivAgeFilter.R18 && !string.IsNullOrWhiteSpace(trimmed))
        {
            bool alreadyContainsR18 = trimmed.Contains("R-18", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("R18", StringComparison.OrdinalIgnoreCase);

            if (!alreadyContainsR18)
            {
                return $"{trimmed} R-18";
            }
        }

        return trimmed;
    }

    public static IReadOnlyList<PixivArtwork> FilterByAge(IReadOnlyList<PixivArtwork> artworks, PixivAgeFilter ageFilter) =>
        ageFilter switch
        {
            PixivAgeFilter.AllAge => artworks.Where(static a => a.XRestrict == 0).ToList(),
            PixivAgeFilter.R18 => artworks.Where(static a => a.XRestrict > 0).ToList(),
            _ => artworks
        };

    private async Task<string> GetAuthenticatedAppJsonAsync(string url, CancellationToken cancellationToken)
    {
        string accessToken = await _authService.GetValidAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        (HttpStatusCode statusCode, string body) = await SendAppRequestAsync(url, accessToken, cancellationToken).ConfigureAwait(false);

        if (statusCode == HttpStatusCode.Unauthorized)
        {
            _authService.InvalidateAccessToken();
            accessToken = await _authService.GetValidAccessTokenAsync(cancellationToken).ConfigureAwait(false);
            (statusCode, body) = await SendAppRequestAsync(url, accessToken, cancellationToken).ConfigureAwait(false);
        }

        if ((int)statusCode is >= 200 and <= 299)
        {
            return body;
        }

        throw statusCode switch
        {
            HttpStatusCode.Unauthorized => new PixivApiException(
                "Pixiv session expired. Re-check your Refresh Token in Settings.",
                isAuthenticationRequired: true,
                statusCode: 401),
            HttpStatusCode.Forbidden => new PixivApiException(
                "Pixiv denied access to this resource (HTTP 403).",
                statusCode: 403),
            HttpStatusCode.NotFound => new PixivApiException(
                "Requested Pixiv item was not found (HTTP 404).",
                statusCode: 404),
            HttpStatusCode.TooManyRequests => new PixivApiException(
                "Pixiv rate limit reached (HTTP 429). Please wait a moment and try again.",
                statusCode: 429),
            _ => new PixivApiException(
                $"Pixiv request failed (HTTP {(int)statusCode}).",
                statusCode: (int)statusCode)
        };
    }

    private async Task<(HttpStatusCode StatusCode, string Body)> SendAppRequestAsync(
        string url,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.TryAddWithoutValidation("User-Agent", PixivApiConstants.AppUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", PixivApiConstants.AppApiReferer);
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));

        try
        {
            using HttpResponseMessage response = await _appHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return (response.StatusCode, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new PixivApiException("Connection to Pixiv timed out.", innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PixivApiException("Could not reach Pixiv. Check your internet connection.", innerException: ex);
        }
    }

    private async Task<string?> TryGetPublicWebJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", PixivApiConstants.WebUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", PixivApiConstants.WebReferer);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));

        try
        {
            using HttpResponseMessage response = await _webHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Resilient fallback if public AJAX endpoint is throttled or unavailable.
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsAppHttpClient)
        {
            _appHttpClient.Dispose();
        }

        if (_ownsWebHttpClient)
        {
            _webHttpClient.Dispose();
        }
    }
}
