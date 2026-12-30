using System.Globalization;
using System.Text.RegularExpressions;
using Miharu.Core.MangaDex;
using Miharu.Core.Pixiv;

namespace Miharu.Core.Downloads;

/// <summary>
/// Result of classifying a user-submitted download URL.
/// </summary>
public sealed record ClassifiedDownloadUrl(
    DownloadSourceKind SourceKind,
    string CanonicalUrl,
    string SiteName,
    string? ExternalItemId,
    string InitialTitle);

/// <summary>
/// Pure URL classifier and multi-line paste extractor for Miharu's Hybrid Downloader.
/// </summary>
public static partial class DownloadUrlClassifier
{
    private static readonly char[] WrapperTrimChars = ['"', '\'', '<', '>', ',', ';'];

    /// <summary>
    /// Extracts deduplicated candidate URL tokens from single-line or multi-line clipboard/textbox input.
    /// </summary>
    public static IReadOnlyList<string> ExtractCandidateUrls(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return [];
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string[] lines = rawInput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string line in lines)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            string[] tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string rawToken in tokens)
            {
                string cleaned = rawToken.Trim(WrapperTrimChars);
                if (string.IsNullOrWhiteSpace(cleaned))
                {
                    continue;
                }

                if (seen.Add(cleaned))
                {
                    results.Add(cleaned);
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Classifies a single URL into <see cref="DownloadSourceKind.Pixiv"/>, <see cref="DownloadSourceKind.Hitomi"/>,
    /// <see cref="DownloadSourceKind.MangaDex"/>, or generic <see cref="DownloadSourceKind.GalleryDl"/>.
    /// </summary>
    public static bool TryClassify(string? rawUrl, out ClassifiedDownloadUrl? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim().Trim(WrapperTrimChars);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        // 1. Native C# Pixiv Artwork URLs (supports standard, localized, and legacy member_illust.php links)
        if (PixivUrlParser.TryParse(trimmed, out PixivUrlTarget? pixivTarget) &&
            pixivTarget is { Kind: PixivUrlKind.Artwork, NumericId: > 0 })
        {
            string idText = pixivTarget.NumericId.Value.ToString(CultureInfo.InvariantCulture);
            result = new ClassifiedDownloadUrl(
                SourceKind: DownloadSourceKind.Pixiv,
                CanonicalUrl: $"https://www.pixiv.net/artworks/{idText}",
                SiteName: "Pixiv",
                ExternalItemId: idText,
                InitialTitle: $"Pixiv Artwork #{idText}");
            return true;
        }

        string candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed.TrimStart('/')}";

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !uri.Host.Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        string canonicalUrl = uri.AbsoluteUri;

        // 2. Hitomi.la URLs
        if (IsHostOrSubdomain(host, "hitomi.la"))
        {
            string? galleryId = TryExtractHitomiGalleryId(uri.AbsolutePath);
            string title = galleryId is not null
                ? $"Hitomi Gallery #{galleryId}"
                : BuildFallbackTitle("Hitomi.la", uri);

            result = new ClassifiedDownloadUrl(
                SourceKind: DownloadSourceKind.Hitomi,
                CanonicalUrl: canonicalUrl,
                SiteName: "Hitomi.la",
                ExternalItemId: galleryId,
                InitialTitle: title);
            return true;
        }

        // 3. MangaDex URLs (/chapter/{uuid} and /title/{uuid})
        if (IsHostOrSubdomain(host, "mangadex.org"))
        {
            if (MangaDexUrlParser.TryParse(trimmed, out MangaDexUrlTarget? mdTarget) && mdTarget is not null)
            {
                string prefix = mdTarget.Kind == MangaDexUrlKind.Chapter ? "MangaDex Chapter" : "MangaDex Title";
                result = new ClassifiedDownloadUrl(
                    SourceKind: DownloadSourceKind.MangaDex,
                    CanonicalUrl: mdTarget.CanonicalUrl,
                    SiteName: "MangaDex",
                    ExternalItemId: mdTarget.Id,
                    InitialTitle: $"{prefix} #{mdTarget.Id[..8]}");
                return true;
            }

            string? itemId = TryExtractMangaDexItemId(uri.AbsolutePath);
            string title = itemId is not null
                ? $"MangaDex #{itemId}"
                : BuildFallbackTitle("MangaDex", uri);

            result = new ClassifiedDownloadUrl(
                SourceKind: DownloadSourceKind.MangaDex,
                CanonicalUrl: canonicalUrl,
                SiteName: "MangaDex",
                ExternalItemId: itemId,
                InitialTitle: title);
            return true;
        }

        // 4. Generic gallery-dl URLs (including non-artwork Pixiv URLs or any supported site)
        string siteName = FormatSiteName(host);
        result = new ClassifiedDownloadUrl(
            SourceKind: DownloadSourceKind.GalleryDl,
            CanonicalUrl: canonicalUrl,
            SiteName: siteName,
            ExternalItemId: TryExtractGenericTrailingId(uri.AbsolutePath),
            InitialTitle: BuildFallbackTitle(siteName, uri));
        return true;
    }

    /// <summary>
    /// Computes the normalized per-domain rate-limiting key used by the queue concurrency scheduler.
    /// </summary>
    public static string GetRateLimitDomainKey(DownloadSourceKind sourceKind, string sourceUrl)
    {
        if (sourceKind == DownloadSourceKind.Pixiv)
        {
            return "pixiv.net";
        }

        if (sourceKind == DownloadSourceKind.Hitomi)
        {
            return "hitomi.la";
        }

        if (sourceKind == DownloadSourceKind.MangaDex)
        {
            return "mangadex.org";
        }

        if (Uri.TryCreate(sourceUrl, UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            string host = uri.Host.ToLowerInvariant();
            return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        }

        return "gallery-dl";
    }

    /// <summary>
    /// Returns a compact user-facing badge label for the source kind.
    /// </summary>
    public static string GetSourceDisplayLabel(DownloadSourceKind sourceKind) => sourceKind switch
    {
        DownloadSourceKind.Pixiv => "Pixiv",
        DownloadSourceKind.MangaDex => "MangaDex",
        DownloadSourceKind.Hitomi => "Hitomi.la",
        _ => "gallery-dl"
    };

    private static bool IsHostOrSubdomain(string host, string domain) =>
        string.Equals(host, domain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith($".{domain}", StringComparison.OrdinalIgnoreCase);

    private static string FormatSiteName(string host)
    {
        string normalized = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? host[4..]
            : host;

        return string.IsNullOrWhiteSpace(normalized) ? "Other" : normalized;
    }

    private static string BuildFallbackTitle(string siteName, Uri uri)
    {
        string path = uri.AbsolutePath.Trim('/');
        if (string.IsNullOrWhiteSpace(path))
        {
            return siteName;
        }

        string decoded = Uri.UnescapeDataString(path);
        return decoded.Length > 72 ? $"{siteName} — {decoded[..72]}..." : $"{siteName} — {decoded}";
    }

    private static string? TryExtractHitomiGalleryId(string absolutePath)
    {
        Match match = HitomiIdRegex().Match(absolutePath);
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static string? TryExtractMangaDexItemId(string absolutePath)
    {
        string[] segments = absolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (string.Equals(segments[i], "title", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(segments[i], "chapter", StringComparison.OrdinalIgnoreCase))
            {
                string candidate = segments[i + 1];
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string? TryExtractGenericTrailingId(string absolutePath)
    {
        string[] segments = absolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string segment = Path.GetFileNameWithoutExtension(segments[i]);
            if (segment.Length is >= 2 and <= 32 && segment.All(char.IsAsciiDigit))
            {
                return segment;
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?:/(?:galleries|reader)/|-)(?<id>\d+)(?:\.html)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HitomiIdRegex();
}
