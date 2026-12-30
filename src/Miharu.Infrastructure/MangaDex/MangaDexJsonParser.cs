using System.Globalization;
using System.Text.Json;
using Miharu.Core.MangaDex;
using Miharu.Core.Sorting;

namespace Miharu.Infrastructure.MangaDex;

/// <summary>
/// Pure zero-reflection <see cref="JsonDocument"/> parser for MangaDex REST API v5 payloads.
/// </summary>
public static class MangaDexJsonParser
{
    public static MangaDexPagedResult<MangaDexManga> ParseMangaList(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        int total = GetInt32(root, "total");
        int offset = GetInt32(root, "offset");
        int limit = GetInt32(root, "limit");

        var items = new List<MangaDexManga>();
        if (root.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement itemEl in dataEl.EnumerateArray())
            {
                MangaDexManga? parsed = ParseMangaElement(itemEl);
                if (parsed is not null)
                {
                    items.Add(parsed);
                }
            }
        }

        return new MangaDexPagedResult<MangaDexManga>(items, total, offset, limit);
    }

    public static MangaDexManga ParseMangaDetail(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("data", out JsonElement dataEl) || dataEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("MangaDex response did not contain a valid manga object.");
        }

        return ParseMangaElement(dataEl)
               ?? throw new InvalidOperationException("MangaDex manga payload is missing required fields.");
    }

    public static MangaDexPagedResult<MangaDexChapter> ParseChapterFeed(string json, string? fallbackMangaId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        int total = GetInt32(root, "total");
        int offset = GetInt32(root, "offset");
        int limit = GetInt32(root, "limit");

        var items = new List<MangaDexChapter>();
        if (root.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement itemEl in dataEl.EnumerateArray())
            {
                (MangaDexChapter? chapter, _) = ParseChapterElement(itemEl, fallbackMangaId);
                if (chapter is not null)
                {
                    items.Add(chapter);
                }
            }
        }

        return new MangaDexPagedResult<MangaDexChapter>(items, total, offset, limit);
    }

    public static (MangaDexChapter Chapter, string? MangaId) ParseSingleChapter(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("data", out JsonElement dataEl) || dataEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("MangaDex response did not contain a valid chapter object.");
        }

        (MangaDexChapter? chapter, string? mangaId) = ParseChapterElement(dataEl, null);
        if (chapter is null)
        {
            throw new InvalidOperationException("MangaDex chapter payload is missing required fields.");
        }

        return (chapter, mangaId);
    }

    public static MangaDexAtHomeServer ParseAtHomeServer(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string baseUrl = GetString(root, "baseUrl") ?? string.Empty;
        string hash = string.Empty;
        var dataFiles = new List<string>();
        var dataSaverFiles = new List<string>();

        if (root.TryGetProperty("chapter", out JsonElement chapterEl) && chapterEl.ValueKind == JsonValueKind.Object)
        {
            hash = GetString(chapterEl, "hash") ?? string.Empty;
            ReadStringArray(chapterEl, "data", dataFiles);
            ReadStringArray(chapterEl, "dataSaver", dataSaverFiles);
        }

        return new MangaDexAtHomeServer(baseUrl, hash, dataFiles, dataSaverFiles);
    }

    public static IReadOnlyList<MangaDexTag> ParseTagList(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var tags = new List<MangaDexTag>();
        if (root.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement tagEl in dataEl.EnumerateArray())
            {
                string? tagId = GetString(tagEl, "id");
                if (string.IsNullOrWhiteSpace(tagId))
                {
                    continue;
                }

                if (tagEl.TryGetProperty("attributes", out JsonElement attrs) && attrs.ValueKind == JsonValueKind.Object)
                {
                    string? tagName = attrs.TryGetProperty("name", out JsonElement nameEl)
                        ? ResolveLocalizedString(nameEl)
                        : null;
                    string? group = GetString(attrs, "group");
                    if (!string.IsNullOrWhiteSpace(tagName))
                    {
                        tags.Add(new MangaDexTag(tagId.Trim(), tagName.Trim(), group?.Trim()));
                    }
                }
            }
        }

        tags.Sort(static (a, b) =>
        {
            int g = string.Compare(a.Group ?? string.Empty, b.Group ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            return g != 0 ? g : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return tags;
    }

    public static MangaDexMangaStatistics? ParseMangaStatistics(string json, string mangaId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("statistics", out JsonElement statsObj) || statsObj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement mangaStats = default;
        bool found = false;
        string trimmedId = mangaId.Trim();
        if (statsObj.TryGetProperty(trimmedId, out JsonElement direct) && direct.ValueKind == JsonValueKind.Object)
        {
            mangaStats = direct;
            found = true;
        }
        else
        {
            foreach (JsonProperty prop in statsObj.EnumerateObject())
            {
                if (string.Equals(prop.Name, trimmedId, StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.Object)
                {
                    mangaStats = prop.Value;
                    found = true;
                    break;
                }
            }
        }

        if (!found)
        {
            return null;
        }

        int follows = Math.Max(0, GetInt32(mangaStats, "follows"));
        double? rating = null;

        if (mangaStats.TryGetProperty("rating", out JsonElement ratingEl) && ratingEl.ValueKind == JsonValueKind.Object)
        {
            rating = GetNullableDouble(ratingEl, "bayesian") ?? GetNullableDouble(ratingEl, "average");
            if (rating is <= 0)
            {
                rating = null;
            }
        }

        return new MangaDexMangaStatistics(trimmedId, rating, follows);
    }

    public static IReadOnlyList<MangaDexCoverArt> ParseCoverList(string json, string mangaId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(mangaId);

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var covers = new List<MangaDexCoverArt>();
        if (root.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement coverEl in dataEl.EnumerateArray())
            {
                string? id = GetString(coverEl, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                if (!coverEl.TryGetProperty("attributes", out JsonElement attrs) || attrs.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? fileName = GetString(attrs, "fileName");
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    continue;
                }

                string? volume = GetString(attrs, "volume");
                string? locale = GetString(attrs, "locale");
                string? description = GetString(attrs, "description");

                covers.Add(new MangaDexCoverArt(
                    Id: id.Trim(),
                    MangaId: mangaId.Trim(),
                    Volume: string.IsNullOrWhiteSpace(volume) ? null : volume.Trim(),
                    FileName: fileName.Trim(),
                    Locale: string.IsNullOrWhiteSpace(locale) ? null : locale.Trim(),
                    Description: string.IsNullOrWhiteSpace(description) ? null : description.Trim()));
            }
        }

        covers.Sort(static (a, b) =>
        {
            bool aHasVol = !string.IsNullOrWhiteSpace(a.Volume);
            bool bHasVol = !string.IsNullOrWhiteSpace(b.Volume);
            if (aHasVol != bHasVol)
            {
                return aHasVol ? -1 : 1;
            }

            int volCmp = NaturalStringComparer.OrdinalIgnoreCase.Compare(a.Volume ?? string.Empty, b.Volume ?? string.Empty);
            if (volCmp != 0)
            {
                return volCmp;
            }

            int locCmp = string.Compare(a.Locale ?? string.Empty, b.Locale ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            return locCmp != 0 ? locCmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });

        return covers;
    }

    private static MangaDexManga? ParseMangaElement(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? id = GetString(el, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        string title = $"MangaDex #{id[..Math.Min(8, id.Length)]}";
        string? description = null;
        string? status = null;
        string? contentRating = null;
        string? originalLanguage = null;
        string? publicationDemographic = null;
        int? year = null;
        var tags = new List<MangaDexTag>();

        if (el.TryGetProperty("attributes", out JsonElement attrs) && attrs.ValueKind == JsonValueKind.Object)
        {
            string? resolvedTitle = ResolveLocalizedTitle(attrs);
            if (!string.IsNullOrWhiteSpace(resolvedTitle))
            {
                title = resolvedTitle;
            }

            if (attrs.TryGetProperty("description", out JsonElement descEl))
            {
                description = ResolveLocalizedString(descEl);
            }

            status = GetString(attrs, "status");
            contentRating = GetString(attrs, "contentRating");
            originalLanguage = GetString(attrs, "originalLanguage");
            publicationDemographic = GetString(attrs, "publicationDemographic");
            year = GetNullableInt32(attrs, "year");

            if (attrs.TryGetProperty("tags", out JsonElement tagsEl) && tagsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement tagEl in tagsEl.EnumerateArray())
                {
                    string? tagId = GetString(tagEl, "id");
                    if (tagEl.TryGetProperty("attributes", out JsonElement tagAttrs) && tagAttrs.ValueKind == JsonValueKind.Object)
                    {
                        string? tagName = tagAttrs.TryGetProperty("name", out JsonElement nameEl)
                            ? ResolveLocalizedString(nameEl)
                            : null;
                        string? group = GetString(tagAttrs, "group");
                        if (!string.IsNullOrWhiteSpace(tagName))
                        {
                            tags.Add(new MangaDexTag(tagId ?? string.Empty, tagName.Trim(), group));
                        }
                    }
                }
            }
        }

        string? coverFileName = null;
        string? author = null;
        string? authorId = null;
        string? artist = null;
        string? artistId = null;
        var relatedLinks = new List<MangaDexRelatedMangaLink>();
        HashSet<string>? seenRelatedIds = null;

        if (el.TryGetProperty("relationships", out JsonElement relsEl) && relsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement relEl in relsEl.EnumerateArray())
            {
                string? relType = GetString(relEl, "type");
                if (string.IsNullOrWhiteSpace(relType))
                {
                    continue;
                }

                if (string.Equals(relType, "manga", StringComparison.OrdinalIgnoreCase))
                {
                    string? relId = GetString(relEl, "id");
                    string? relatedKind = GetString(relEl, "related");
                    if (!string.IsNullOrWhiteSpace(relId) && !string.IsNullOrWhiteSpace(relatedKind) &&
                        !string.Equals(relId, id, StringComparison.OrdinalIgnoreCase))
                    {
                        seenRelatedIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (seenRelatedIds.Add(relId.Trim()))
                        {
                            relatedLinks.Add(new MangaDexRelatedMangaLink(relId.Trim(), relatedKind.Trim()));
                        }
                    }

                    continue;
                }

                if (!relEl.TryGetProperty("attributes", out JsonElement relAttrs) || relAttrs.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (string.Equals(relType, "cover_art", StringComparison.OrdinalIgnoreCase) && coverFileName is null)
                {
                    coverFileName = GetString(relAttrs, "fileName");
                }
                else if (string.Equals(relType, "author", StringComparison.OrdinalIgnoreCase) && author is null)
                {
                    author = GetString(relAttrs, "name");
                    authorId = GetString(relEl, "id");
                }
                else if (string.Equals(relType, "artist", StringComparison.OrdinalIgnoreCase) && artist is null)
                {
                    artist = GetString(relAttrs, "name");
                    artistId = GetString(relEl, "id");
                }
            }
        }

        return new MangaDexManga(
            Id: id,
            Title: title,
            Description: description,
            Author: author,
            Artist: artist,
            Status: status,
            ContentRating: contentRating,
            Year: year,
            CoverFileName: coverFileName,
            Tags: tags,
            OriginalLanguage: originalLanguage,
            AuthorId: string.IsNullOrWhiteSpace(authorId) ? null : authorId.Trim(),
            ArtistId: string.IsNullOrWhiteSpace(artistId) ? null : artistId.Trim(),
            PublicationDemographic: string.IsNullOrWhiteSpace(publicationDemographic) ? null : publicationDemographic.Trim(),
            RelatedManga: relatedLinks.Count > 0 ? relatedLinks : []);
    }

    private static (MangaDexChapter? Chapter, string? MangaId) ParseChapterElement(JsonElement el, string? fallbackMangaId)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        string? id = GetString(el, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return (null, null);
        }

        string? volume = null;
        string? chapterNumber = null;
        string? title = null;
        string translatedLanguage = "en";
        int pages = 0;
        string? externalUrl = null;
        DateTimeOffset publishAt = DateTimeOffset.UtcNow;

        if (el.TryGetProperty("attributes", out JsonElement attrs) && attrs.ValueKind == JsonValueKind.Object)
        {
            volume = GetString(attrs, "volume");
            chapterNumber = GetString(attrs, "chapter");
            title = GetString(attrs, "title");
            translatedLanguage = GetString(attrs, "translatedLanguage") ?? "en";
            pages = GetInt32(attrs, "pages");
            externalUrl = GetString(attrs, "externalUrl");

            string? publishText = GetString(attrs, "publishAt") ?? GetString(attrs, "readableAt") ?? GetString(attrs, "createdAt");
            if (!string.IsNullOrWhiteSpace(publishText) &&
                DateTimeOffset.TryParse(publishText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedDate))
            {
                publishAt = parsedDate;
            }
        }

        string? mangaId = fallbackMangaId;
        string? scanlationGroup = null;

        if (el.TryGetProperty("relationships", out JsonElement relsEl) && relsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement relEl in relsEl.EnumerateArray())
            {
                string? relType = GetString(relEl, "type");
                if (string.Equals(relType, "manga", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(mangaId))
                {
                    mangaId = GetString(relEl, "id");
                }
                else if (string.Equals(relType, "scanlation_group", StringComparison.OrdinalIgnoreCase) && scanlationGroup is null)
                {
                    if (relEl.TryGetProperty("attributes", out JsonElement relAttrs) && relAttrs.ValueKind == JsonValueKind.Object)
                    {
                        scanlationGroup = GetString(relAttrs, "name");
                    }
                }
            }
        }

        var chapter = new MangaDexChapter(
            Id: id,
            MangaId: mangaId ?? string.Empty,
            Volume: string.IsNullOrWhiteSpace(volume) ? null : volume.Trim(),
            ChapterNumber: string.IsNullOrWhiteSpace(chapterNumber) ? null : chapterNumber.Trim(),
            Title: string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
            TranslatedLanguage: translatedLanguage.Trim(),
            ScanlationGroup: string.IsNullOrWhiteSpace(scanlationGroup) ? null : scanlationGroup.Trim(),
            PageCount: Math.Max(0, pages),
            ExternalUrl: string.IsNullOrWhiteSpace(externalUrl) ? null : externalUrl.Trim(),
            PublishAtUtc: publishAt);

        return (chapter, mangaId);
    }

    private static string? ResolveLocalizedTitle(JsonElement attrs)
    {
        if (attrs.TryGetProperty("title", out JsonElement titleEl))
        {
            string? primary = ResolveLocalizedString(titleEl);
            if (!string.IsNullOrWhiteSpace(primary))
            {
                // Prefer English from altTitles if primary title is non-English and an English altTitle exists.
                if (titleEl.ValueKind == JsonValueKind.Object &&
                    !TryGetNonEmptyProperty(titleEl, "en", out _) &&
                    attrs.TryGetProperty("altTitles", out JsonElement altEl) &&
                    altEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement altEntry in altEl.EnumerateArray())
                    {
                        if (altEntry.ValueKind == JsonValueKind.Object &&
                            TryGetNonEmptyProperty(altEntry, "en", out string? enAlt))
                        {
                            return enAlt;
                        }
                    }
                }

                return primary;
            }
        }

        if (attrs.TryGetProperty("altTitles", out JsonElement altTitlesEl) && altTitlesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement altEntry in altTitlesEl.EnumerateArray())
            {
                string? resolved = ResolveLocalizedString(altEntry);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved;
                }
            }
        }

        return null;
    }

    private static string? ResolveLocalizedString(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (TryGetNonEmptyProperty(obj, "en", out string? en))
        {
            return en;
        }

        if (TryGetNonEmptyProperty(obj, "ja-ro", out string? jaRo))
        {
            return jaRo;
        }

        if (TryGetNonEmptyProperty(obj, "ja", out string? ja))
        {
            return ja;
        }

        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                string? value = prop.Value.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static bool TryGetNonEmptyProperty(JsonElement obj, string propertyName, out string? value)
    {
        value = null;
        if (obj.TryGetProperty(propertyName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            string? text = el.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                value = text;
                return true;
            }
        }

        return false;
    }

    private static string? GetString(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private static int GetInt32(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetInt32(out int value))
        {
            return value;
        }

        return 0;
    }

    private static int? GetNullableInt32(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetInt32(out int value))
        {
            return value;
        }

        return null;
    }

    private static double? GetNullableDouble(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetDouble(out double value))
        {
            return double.IsFinite(value) ? value : null;
        }

        return null;
    }

    private static void ReadStringArray(JsonElement obj, string propertyName, List<string> destination)
    {
        if (!obj.TryGetProperty(propertyName, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    destination.Add(value);
                }
            }
        }
    }
}
