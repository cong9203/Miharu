using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Pure <see cref="System.Text.Json"/> parsers for Pixiv App API v1/v2 payloads and public Web AJAX Tag endpoints.
/// </summary>
public static partial class PixivJsonParser
{
    public static PixivArtworkPageResult ParseArtworkListResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new PixivArtworkPageResult([], null);
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var artworks = new List<PixivArtwork>();
        if (root.TryGetProperty("illusts", out JsonElement illustsEl) && illustsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in illustsEl.EnumerateArray())
            {
                if (TryParseArtwork(item, out PixivArtwork? artwork) && artwork is not null)
                {
                    artworks.Add(artwork);
                }
            }
        }

        string? nextUrl = GetStringOrNull(root, "next_url");
        return new PixivArtworkPageResult(artworks, nextUrl);
    }

    public static PixivArtwork ParseArtworkDetailResponse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        JsonElement target = root.TryGetProperty("illust", out JsonElement illustEl) && illustEl.ValueKind == JsonValueKind.Object
            ? illustEl
            : root;

        if (TryParseArtwork(target, out PixivArtwork? artwork) && artwork is not null)
        {
            return artwork;
        }

        throw new InvalidDataException("Pixiv artwork detail response did not contain a valid illustration object.");
    }

    public static PixivArtistProfile ParseArtistProfileResponse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("user", out JsonElement userEl) || userEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Pixiv artist profile response did not contain a valid user object.");
        }

        long id = GetInt64(userEl, "id");
        string name = GetStringOrEmpty(userEl, "name");
        string account = GetStringOrEmpty(userEl, "account");
        string? comment = CleanHtmlText(GetStringOrNull(userEl, "comment"));
        string? avatarUrl = ParseAvatarUrl(userEl);

        string? backgroundUrl = null;
        int totalIllusts = 0;
        int totalManga = 0;

        if (root.TryGetProperty("profile", out JsonElement profileEl) && profileEl.ValueKind == JsonValueKind.Object)
        {
            backgroundUrl = GetStringOrNull(profileEl, "background_image_url");
            totalIllusts = GetInt32(profileEl, "total_illusts");
            totalManga = GetInt32(profileEl, "total_manga");
        }

        return new PixivArtistProfile(
            Id: id,
            Name: string.IsNullOrWhiteSpace(name) ? $"Artist {id}" : name,
            Account: account,
            AvatarUrl: avatarUrl,
            BackgroundImageUrl: backgroundUrl,
            Comment: comment,
            TotalIllusts: totalIllusts,
            TotalManga: totalManga);
    }

    public static PixivArtistSearchResult ParseArtistSearchResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new PixivArtistSearchResult([], [], null);
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var artists = new List<PixivArtistSummary>();
        var previewArtworks = new List<PixivArtwork>();

        if (root.TryGetProperty("user_previews", out JsonElement previewsEl) && previewsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement preview in previewsEl.EnumerateArray())
            {
                if (preview.TryGetProperty("user", out JsonElement userEl) && userEl.ValueKind == JsonValueKind.Object)
                {
                    long artistId = GetInt64(userEl, "id");
                    if (artistId > 0)
                    {
                        artists.Add(new PixivArtistSummary(
                            Id: artistId,
                            Name: GetStringOrEmpty(userEl, "name"),
                            Account: GetStringOrEmpty(userEl, "account"),
                            AvatarUrl: ParseAvatarUrl(userEl)));
                    }
                }

                if (preview.TryGetProperty("illusts", out JsonElement illustsEl) && illustsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in illustsEl.EnumerateArray())
                    {
                        if (TryParseArtwork(item, out PixivArtwork? artwork) && artwork is not null)
                        {
                            previewArtworks.Add(artwork);
                        }
                    }
                }
            }
        }

        string? nextUrl = GetStringOrNull(root, "next_url");
        return new PixivArtistSearchResult(artists, previewArtworks, nextUrl);
    }

    /// <summary>
    /// Parses Pixiv's 2 public AJAX tag endpoints (<c>/ajax/search/tags/{tag}</c> and <c>/ajax/search/artworks/{tag}</c>)
    /// with resilient fallbacks when either payload is missing, throttled, or lacks optional fields.
    /// </summary>
    public static PixivTagInfo ParseTagAjaxResponse(
        string tagName,
        string? tagMetadataJson,
        string? artworkSearchJson)
    {
        string normalizedTag = tagName?.Trim() ?? string.Empty;
        string? translatedName = null;
        string? description = null;
        string? coverImageUrl = null;
        int? totalArtworkCount = null;

        if (!string.IsNullOrWhiteSpace(tagMetadataJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(tagMetadataJson);
                JsonElement root = doc.RootElement;
                bool hasError = root.TryGetProperty("error", out JsonElement errEl) && errEl.ValueKind == JsonValueKind.True;
                if (!hasError && root.TryGetProperty("body", out JsonElement body) && body.ValueKind == JsonValueKind.Object)
                {
                    translatedName = ExtractTagTranslation(body, normalizedTag);

                    if (body.TryGetProperty("pixpedia", out JsonElement pixpedia) && pixpedia.ValueKind == JsonValueKind.Object)
                    {
                        string? rawDesc = GetStringOrNull(pixpedia, "abstract")
                            ?? GetStringOrNull(pixpedia, "summary")
                            ?? GetStringOrNull(pixpedia, "description");
                        description = CleanHtmlText(rawDesc);
                        coverImageUrl = GetStringOrNull(pixpedia, "image");
                    }

                    if (string.IsNullOrWhiteSpace(coverImageUrl) &&
                        body.TryGetProperty("breadcrumbs", out JsonElement _))
                    {
                        coverImageUrl = GetStringOrNull(body, "image");
                    }
                }
            }
            catch (JsonException)
            {
                // Graceful fallback if Pixiv throttles or returns non-JSON HTML.
            }
        }

        if (!string.IsNullOrWhiteSpace(artworkSearchJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(artworkSearchJson);
                JsonElement root = doc.RootElement;
                bool hasError = root.TryGetProperty("error", out JsonElement errEl) && errEl.ValueKind == JsonValueKind.True;
                if (!hasError && root.TryGetProperty("body", out JsonElement body) && body.ValueKind == JsonValueKind.Object)
                {
                    totalArtworkCount = TryExtractTotalCount(body, "illustManga")
                        ?? TryExtractTotalCount(body, "illust")
                        ?? TryExtractTotalCount(body, "manga");

                    if (string.IsNullOrWhiteSpace(translatedName))
                    {
                        translatedName = ExtractTagTranslation(body, normalizedTag);
                    }
                }
            }
            catch (JsonException)
            {
                // Graceful fallback if Pixiv throttles or returns non-JSON HTML.
            }
        }

        return new PixivTagInfo(
            TagName: normalizedTag,
            TranslatedName: string.IsNullOrWhiteSpace(translatedName) ? null : translatedName.Trim(),
            Description: string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            CoverImageUrl: string.IsNullOrWhiteSpace(coverImageUrl) ? null : coverImageUrl.Trim(),
            TotalArtworkCount: totalArtworkCount);
    }

    public static bool TryParseArtwork(JsonElement element, out PixivArtwork? artwork)
    {
        artwork = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        long id = GetInt64(element, "id");
        if (id <= 0)
        {
            return false;
        }

        // Skip deleted/private invisible entries if Pixiv flags visible=false
        if (element.TryGetProperty("visible", out JsonElement visibleEl) && visibleEl.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        string title = GetStringOrEmpty(element, "title");
        string caption = CleanHtmlText(GetStringOrNull(element, "caption")) ?? string.Empty;
        string illustType = GetStringOrNull(element, "type") ?? "illust";
        bool isUgoira = string.Equals(illustType, "ugoira", StringComparison.OrdinalIgnoreCase);

        PixivArtistSummary artist = ParseArtistSummary(element);

        string squareMedium = string.Empty;
        string medium = string.Empty;
        string large = string.Empty;
        string originalSingle = string.Empty;

        if (element.TryGetProperty("image_urls", out JsonElement imgUrls) && imgUrls.ValueKind == JsonValueKind.Object)
        {
            squareMedium = GetStringOrEmpty(imgUrls, "square_medium");
            medium = GetStringOrEmpty(imgUrls, "medium");
            large = GetStringOrEmpty(imgUrls, "large");
            originalSingle = GetStringOrEmpty(imgUrls, "original");
        }

        if (string.IsNullOrWhiteSpace(originalSingle)
            && element.TryGetProperty("meta_single_page", out JsonElement singlePage)
            && singlePage.ValueKind == JsonValueKind.Object)
        {
            originalSingle = GetStringOrEmpty(singlePage, "original_image_url");
        }

        var pages = new List<PixivPageImageUrls>();

        if (!isUgoira
            && element.TryGetProperty("meta_pages", out JsonElement metaPages)
            && metaPages.ValueKind == JsonValueKind.Array
            && metaPages.GetArrayLength() > 0)
        {
            foreach (JsonElement pageEl in metaPages.EnumerateArray())
            {
                if (pageEl.TryGetProperty("image_urls", out JsonElement pUrls) && pUrls.ValueKind == JsonValueKind.Object)
                {
                    string pSquare = GetStringOrEmpty(pUrls, "square_medium");
                    string pMed = GetStringOrEmpty(pUrls, "medium");
                    string pLarge = GetStringOrEmpty(pUrls, "large");
                    string pOrig = GetStringOrEmpty(pUrls, "original");
                    pages.Add(new PixivPageImageUrls(pSquare, pMed, pLarge, pOrig));
                }
            }
        }

        if (pages.Count == 0)
        {
            // Single-page artwork OR ugoira static preview fallback (never crash on ugoira).
            string staticOriginal = isUgoira
                ? (!string.IsNullOrWhiteSpace(large) ? large : medium)
                : (!string.IsNullOrWhiteSpace(originalSingle) ? originalSingle : large);

            pages.Add(new PixivPageImageUrls(squareMedium, medium, large, staticOriginal));
        }

        var tags = new List<PixivTag>();
        if (element.TryGetProperty("tags", out JsonElement tagsEl) && tagsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement tagEl in tagsEl.EnumerateArray())
            {
                if (tagEl.ValueKind == JsonValueKind.Object)
                {
                    string tagName = GetStringOrEmpty(tagEl, "name");
                    if (!string.IsNullOrWhiteSpace(tagName))
                    {
                        string? translated = GetStringOrNull(tagEl, "translated_name");
                        tags.Add(new PixivTag(tagName, translated));
                    }
                }
                else if (tagEl.ValueKind == JsonValueKind.String)
                {
                    string? tagName = tagEl.GetString();
                    if (!string.IsNullOrWhiteSpace(tagName))
                    {
                        tags.Add(new PixivTag(tagName));
                    }
                }
            }
        }

        int pageCount = GetInt32(element, "page_count");
        if (pageCount <= 0 || isUgoira)
        {
            pageCount = pages.Count;
        }

        string thumbnailUrl = !string.IsNullOrWhiteSpace(medium)
            ? medium
            : !string.IsNullOrWhiteSpace(squareMedium)
                ? squareMedium
                : large;

        DateTimeOffset createdAt = DateTimeOffset.TryParse(
            GetStringOrNull(element, "create_date"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out DateTimeOffset parsedDate)
            ? parsedDate.ToUniversalTime()
            : DateTimeOffset.UtcNow;

        artwork = new PixivArtwork(
            Id: id,
            Title: string.IsNullOrWhiteSpace(title) ? $"Artwork #{id}" : title,
            Caption: caption,
            Artist: artist,
            ThumbnailUrl: thumbnailUrl,
            Pages: pages,
            Tags: tags,
            PageCount: pageCount,
            Width: GetInt32(element, "width"),
            Height: GetInt32(element, "height"),
            TotalView: GetInt32(element, "total_view"),
            TotalBookmarks: GetInt32(element, "total_bookmarks"),
            XRestrict: GetInt32(element, "x_restrict"),
            CreatedAtUtc: createdAt,
            IllustType: illustType);

        return true;
    }

    private static PixivArtistSummary ParseArtistSummary(JsonElement artworkElement)
    {
        if (artworkElement.TryGetProperty("user", out JsonElement userEl) && userEl.ValueKind == JsonValueKind.Object)
        {
            long id = GetInt64(userEl, "id");
            string name = GetStringOrEmpty(userEl, "name");
            string account = GetStringOrEmpty(userEl, "account");
            string? avatarUrl = ParseAvatarUrl(userEl);
            return new PixivArtistSummary(id, string.IsNullOrWhiteSpace(name) ? $"Artist {id}" : name, account, avatarUrl);
        }

        return new PixivArtistSummary(0, "Unknown Artist", string.Empty, null);
    }

    private static string? ParseAvatarUrl(JsonElement userEl)
    {
        if (userEl.TryGetProperty("profile_image_urls", out JsonElement profileUrls) && profileUrls.ValueKind == JsonValueKind.Object)
        {
            return GetStringOrNull(profileUrls, "medium")
                ?? GetStringOrNull(profileUrls, "px_170x170")
                ?? GetStringOrNull(profileUrls, "px_50x50");
        }

        return null;
    }

    private static string? ExtractTagTranslation(JsonElement body, string tagName)
    {
        if (!body.TryGetProperty("tagTranslation", out JsonElement translationEl) || translationEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Case 1: { "en": "Genshin Impact", ... }
        string? directEn = GetStringOrNull(translationEl, "en");
        if (!string.IsNullOrWhiteSpace(directEn))
        {
            return directEn;
        }

        // Case 2: { "<tagName>": { "en": "Genshin Impact", ... } }
        foreach (JsonProperty prop in translationEl.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                if (string.Equals(prop.Name, tagName, StringComparison.OrdinalIgnoreCase) || translationEl.EnumerateObject().Count() == 1)
                {
                    string? nestedEn = GetStringOrNull(prop.Value, "en")
                        ?? GetStringOrNull(prop.Value, "romaji");
                    if (!string.IsNullOrWhiteSpace(nestedEn))
                    {
                        return nestedEn;
                    }
                }
            }
        }

        return null;
    }

    private static int? TryExtractTotalCount(JsonElement body, string containerName)
    {
        if (body.TryGetProperty(containerName, out JsonElement container)
            && container.ValueKind == JsonValueKind.Object
            && container.TryGetProperty("total", out JsonElement totalEl))
        {
            if (totalEl.ValueKind == JsonValueKind.Number && totalEl.TryGetInt32(out int count))
            {
                return Math.Max(0, count);
            }

            if (totalEl.ValueKind == JsonValueKind.String
                && int.TryParse(totalEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return Math.Max(0, parsed);
            }
        }

        return null;
    }

    private static string? CleanHtmlText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string withLineBreaks = BrTagRegex().Replace(raw, "\n");
        string stripped = HtmlTagRegex().Replace(withLineBreaks, string.Empty);
        string decoded = WebUtility.HtmlDecode(stripped).Trim();
        return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
    }

    private static string GetStringOrEmpty(JsonElement element, string propertyName) =>
        GetStringOrNull(element, propertyName) ?? string.Empty;

    private static string? GetStringOrNull(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
        {
            string? val = prop.GetString();
            return string.IsNullOrWhiteSpace(val) ? null : val;
        }

        return null;
    }

    private static int GetInt32(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement prop))
        {
            return 0;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static long GetInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement prop))
        {
            return 0;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
        {
            return parsed;
        }

        return 0;
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}
