using System.Globalization;

namespace Miharu.Core.MangaDex;

/// <summary>
/// Reading and download image quality preference for MangaDex@Home (<c>dataSaver</c> vs <c>data</c>).
/// </summary>
public enum MangaDexReadingQuality
{
    DataSaver = 0,
    Original = 1
}

/// <summary>
/// Browse feed tabs hosted in <c>MangaDexView</c>.
/// </summary>
public enum MangaDexBrowseTab
{
    Saved = 0,
    Updates = 1,
    Latest = 2,
    Popular = 3,
    Search = 4
}

/// <summary>
/// Supported MangaDex chapter language options and normalization helpers.
/// </summary>
public static class MangaDexLanguage
{
    public const string English = "en";
    public const string Vietnamese = "vi";
    public const string Japanese = "ja";
    public const string Korean = "ko";
    public const string Chinese = "zh";

    public static readonly string[] SupportedCodes = [English, Vietnamese, Japanese, Korean, Chinese];
    public static readonly string[] DefaultCodes = [English, Vietnamese];

    public static string GetDisplayLabel(string? code) => NormalizeCode(code) switch
    {
        English => "English (en)",
        Vietnamese => "Vietnamese (vi)",
        Japanese => "Japanese (ja)",
        Korean => "Korean (ko)",
        Chinese => "Chinese (zh)",
        _ => string.IsNullOrWhiteSpace(code) ? "Unknown" : code.Trim().ToUpperInvariant()
    };

    public static string GetCompactCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? "?" : code.Trim().ToUpperInvariant();

    public static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        string lower = code.Trim().ToLowerInvariant();
        return lower switch
        {
            "zh-hk" or "zh-ro" => Chinese,
            _ => lower
        };
    }

    public static string[] SanitizeCodes(IEnumerable<string>? codes, bool allowEmptyForAll = true)
    {
        if (codes is null)
        {
            return [.. DefaultCodes];
        }

        var result = new List<string>(SupportedCodes.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in codes)
        {
            string normalized = NormalizeCode(raw);
            if (SupportedCodes.Contains(normalized, StringComparer.OrdinalIgnoreCase) && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        if (result.Count == 0 && !allowEmptyForAll)
        {
            return [English];
        }

        return [.. result];
    }
}

/// <summary>
/// Supported MangaDex content rating values and normalization helpers.
/// </summary>
public static class MangaDexContentRating
{
    public const string Safe = "safe";
    public const string Suggestive = "suggestive";
    public const string Erotica = "erotica";
    public const string Pornographic = "pornographic";

    public static readonly string[] SupportedRatings = [Safe, Suggestive, Erotica, Pornographic];
    public static readonly string[] DefaultRatings = [Safe, Suggestive];

    public static string GetDisplayLabel(string? rating) => rating?.Trim().ToLowerInvariant() switch
    {
        Safe => "Safe",
        Suggestive => "Suggestive",
        Erotica => "Erotica",
        Pornographic => "Pornographic",
        _ => "Unknown"
    };

    public static string[] SanitizeRatings(IEnumerable<string>? ratings)
    {
        if (ratings is null)
        {
            return [.. DefaultRatings];
        }

        var result = new List<string>(SupportedRatings.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in ratings)
        {
            string normalized = raw?.Trim().ToLowerInvariant() ?? string.Empty;
            if (SupportedRatings.Contains(normalized, StringComparer.OrdinalIgnoreCase) && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result.Count == 0 ? [.. DefaultRatings] : [.. result];
    }
}

/// <summary>
/// Preload window clamping helper for MangaDex streaming (0–4 pages).
/// </summary>
public static class MangaDexPreloadHelper
{
    public const int MinPreloadPages = 0;
    public const int MaxPreloadPages = 4;

    public static int ClampPreloadCount(int count) => Math.Clamp(count, MinPreloadPages, MaxPreloadPages);
}

/// <summary>
/// Supported MangaDex publication demographic values and display helpers.
/// </summary>
public static class MangaDexPublicationDemographic
{
    public const string Shounen = "shounen";
    public const string Shoujo = "shoujo";
    public const string Josei = "josei";
    public const string Seinen = "seinen";

    public static readonly string[] SupportedDemographics = [Shounen, Shoujo, Josei, Seinen];

    public static string GetDisplayLabel(string? demographic) => demographic?.Trim().ToLowerInvariant() switch
    {
        Shounen => "Shounen",
        Shoujo => "Shoujo",
        Josei => "Josei",
        Seinen => "Seinen",
        _ => "All Demographics"
    };
}

/// <summary>
/// Lightweight reference to a related manga parsed from a title's <c>relationships[]</c> array.
/// </summary>
public sealed record MangaDexRelatedMangaLink(
    string MangaId,
    string RelationshipType)
{
    public string RelationshipDisplayLabel => GetRelationshipDisplayLabel(RelationshipType);

    public static string GetRelationshipDisplayLabel(string? rawType) => rawType?.Trim().ToLowerInvariant() switch
    {
        "prequel" => "Prequel",
        "sequel" => "Sequel",
        "spin_off" => "Spin-off",
        "side_story" => "Side Story",
        "main_story" => "Main Story",
        "alternate_story" => "Alternate Story",
        "alternate_version" => "Alternate Version",
        "adapted_from" => "Adapted From",
        "shared_universe" => "Shared Universe",
        "colored" => "Colored",
        "doujinshi" => "Doujinshi",
        "monochrome" => "Monochrome",
        "preserialization" => "Pre-Serialization",
        "serialization" => "Serialization",
        "same_franchise" => "Same Franchise",
        "based_on" => "Based On",
        _ => "Related"
    };
}

/// <summary>
/// Resolved related manga card model combining relationship metadata and batch-fetched details.
/// </summary>
public sealed record MangaDexRelatedMangaItem(
    MangaDexManga Manga,
    string RelationshipType)
{
    public string RelationshipDisplayLabel => MangaDexRelatedMangaLink.GetRelationshipDisplayLabel(RelationshipType);
}

/// <summary>
/// Rating and follow counts returned by <c>GET /statistics/manga/{uuid}</c>.
/// </summary>
public sealed record MangaDexMangaStatistics(
    string MangaId,
    double? Rating,
    int Follows)
{
    public bool HasRating => Rating is > 0;

    public string FormatRating() =>
        Rating is > 0 ? Rating.Value.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;

    public string FormatFollows() => FormatCompactCount(Follows);

    public static string FormatCompactCount(int count)
    {
        int safe = Math.Max(0, count);
        if (safe >= 1_000_000)
        {
            return $"{safe / 1_000_000.0:0.0}M";
        }

        if (safe >= 1_000)
        {
            return $"{safe / 1_000.0:0.0}K";
        }

        return safe.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Volume cover art entry returned by <c>GET /cover?manga[]={uuid}</c>.
/// </summary>
public sealed record MangaDexCoverArt(
    string Id,
    string MangaId,
    string? Volume,
    string FileName,
    string? Locale = null,
    string? Description = null)
{
    public string? ThumbnailUrl => MangaDexManga.BuildCoverUrl(MangaId, FileName, ".256.jpg");

    public string? MediumUrl => MangaDexManga.BuildCoverUrl(MangaId, FileName, ".512.jpg");

    public string? OriginalUrl => MangaDexManga.BuildCoverUrl(MangaId, FileName, string.Empty);

    public string VolumeLabel => !string.IsNullOrWhiteSpace(Volume)
        ? $"Vol. {Volume.Trim()}"
        : "Cover";

    public string LocaleDisplayLabel => string.IsNullOrWhiteSpace(Locale)
        ? string.Empty
        : Locale.Trim().ToUpperInvariant();
}

/// <summary>
/// Tag metadata attached to a MangaDex title.
/// </summary>
public sealed record MangaDexTag(
    string Id,
    string Name,
    string? Group = null);

/// <summary>
/// Immutable domain model representing a MangaDex manga title.
/// </summary>
public sealed record MangaDexManga(
    string Id,
    string Title,
    string? Description,
    string? Author,
    string? Artist,
    string? Status,
    string? ContentRating,
    int? Year,
    string? CoverFileName,
    IReadOnlyList<MangaDexTag> Tags,
    string? OriginalLanguage = null,
    string? AuthorId = null,
    string? ArtistId = null,
    string? PublicationDemographic = null,
    IReadOnlyList<MangaDexRelatedMangaLink>? RelatedManga = null)
{
    public string? CoverThumbnailUrl => BuildCoverUrl(Id, CoverFileName, ".256.jpg");

    public string? CoverDetailUrl => BuildCoverUrl(Id, CoverFileName, ".512.jpg");

    public string? PrimaryCreator =>
        !string.IsNullOrWhiteSpace(Author)
            ? Author
            : (!string.IsNullOrWhiteSpace(Artist) ? Artist : null);

    public string StatusDisplayLabel => Status?.Trim().ToLowerInvariant() switch
    {
        "ongoing" => "Ongoing",
        "completed" => "Completed",
        "hiatus" => "Hiatus",
        "cancelled" => "Cancelled",
        _ => string.IsNullOrWhiteSpace(Status) ? "Unknown" : Status.Trim()
    };

    public string RatingDisplayLabel => MangaDexContentRating.GetDisplayLabel(ContentRating);

    public bool IsAdultRating =>
        string.Equals(ContentRating, MangaDexContentRating.Erotica, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ContentRating, MangaDexContentRating.Pornographic, StringComparison.OrdinalIgnoreCase);

    public static string? BuildCoverUrl(string? mangaId, string? coverFileName, string suffix)
    {
        if (string.IsNullOrWhiteSpace(mangaId) || string.IsNullOrWhiteSpace(coverFileName))
        {
            return null;
        }

        string safeId = mangaId.Trim();
        string safeFile = coverFileName.Trim();
        return $"https://uploads.mangadex.org/covers/{safeId}/{safeFile}{suffix}";
    }
}

/// <summary>
/// Immutable domain model representing a MangaDex chapter in a manga's feed.
/// </summary>
public sealed record MangaDexChapter(
    string Id,
    string MangaId,
    string? Volume,
    string? ChapterNumber,
    string? Title,
    string TranslatedLanguage,
    string? ScanlationGroup,
    int PageCount,
    string? ExternalUrl,
    DateTimeOffset PublishAtUtc)
{
    /// <summary>
    /// True when the chapter is hosted externally (e.g. MangaPlus) and cannot be streamed or downloaded via MangaDex@Home.
    /// </summary>
    public bool IsExternalOnly => !string.IsNullOrWhiteSpace(ExternalUrl) && PageCount <= 0;

    /// <summary>
    /// Short chapter identifier suitable for folder/archive naming templates (e.g. <c>Ch. 12</c>, <c>Vol. 1 Ch. 3</c>, or <c>Oneshot</c>).
    /// </summary>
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

            return "Oneshot";
        }
    }

    /// <summary>
    /// Full display label combining chapter number and optional chapter title.
    /// </summary>
    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Title)
            ? $"{ShortChapterLabel} — {Title.Trim()}"
            : ShortChapterLabel;

    /// <summary>
    /// Numeric sort key for ascending/descending chapter ordering in Reader and Detail views.
    /// </summary>
    public double SortOrderNumber
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ChapterNumber) &&
                double.TryParse(ChapterNumber.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double ch))
            {
                return ch;
            }

            return 0.0;
        }
    }
}

/// <summary>
/// Generic paginated response returned by MangaDex list endpoints.
/// </summary>
public sealed record MangaDexPagedResult<T>(
    IReadOnlyList<T> Items,
    int Total,
    int Offset,
    int Limit)
{
    public bool HasMore => Offset + Items.Count < Total;
}

/// <summary>
/// Ephemeral MangaDex@Home server response containing base URL, chapter hash, and page filenames.
/// Never cached beyond a single chapter open/download session.
/// </summary>
public sealed record MangaDexAtHomeServer(
    string BaseUrl,
    string ChapterHash,
    IReadOnlyList<string> DataFiles,
    IReadOnlyList<string> DataSaverFiles)
{
    public IReadOnlyList<string> ResolvePageUrls(MangaDexReadingQuality quality)
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(ChapterHash))
        {
            return [];
        }

        string trimmedBase = BaseUrl.TrimEnd('/');
        bool preferDataSaver = quality == MangaDexReadingQuality.DataSaver;

        IReadOnlyList<string> selectedFiles = preferDataSaver
            ? (DataSaverFiles.Count > 0 ? DataSaverFiles : DataFiles)
            : (DataFiles.Count > 0 ? DataFiles : DataSaverFiles);

        string segment = (preferDataSaver && DataSaverFiles.Count > 0) || (!preferDataSaver && DataFiles.Count == 0)
            ? "data-saver"
            : "data";

        if (selectedFiles.Count == 0)
        {
            return [];
        }

        var urls = new List<string>(selectedFiles.Count);
        foreach (string file in selectedFiles)
        {
            if (!string.IsNullOrWhiteSpace(file))
            {
                urls.Add($"{trimmedBase}/{segment}/{ChapterHash}/{file.TrimStart('/')}");
            }
        }

        return urls;
    }
}

/// <summary>
/// Combined chapter and parent manga metadata returned when resolving a single chapter UUID.
/// </summary>
public sealed record MangaDexChapterMetadataResult(
    MangaDexChapter Chapter,
    MangaDexManga? Manga);
