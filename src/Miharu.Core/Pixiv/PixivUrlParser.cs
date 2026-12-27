using System.Globalization;

namespace Miharu.Core.Pixiv;

/// <summary>
/// Recognized Pixiv direct URL resource types.
/// </summary>
public enum PixivUrlKind
{
    Artwork = 0,
    Artist = 1,
    Tag = 2
}

/// <summary>
/// Parsed destination extracted from a pasted Pixiv URL.
/// </summary>
public sealed record PixivUrlTarget(
    PixivUrlKind Kind,
    long? NumericId = null,
    string? TagName = null);

/// <summary>
/// Parses direct Pixiv artwork, artist, and tag URLs without network access.
/// </summary>
public static class PixivUrlParser
{
    /// <summary>
    /// Attempts to parse a Pixiv artwork, artist, or tag URL.
    /// Supports standard <c>pixiv.net</c>, <c>www.pixiv.net</c>, optional language prefixes (<c>/en/</c>),
    /// and legacy <c>member_illust.php</c> / <c>member.php</c> links.
    /// </summary>
    public static bool TryParse(string? input, out PixivUrlTarget? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (!trimmed.Contains("pixiv.net", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed.TrimStart('/')}";

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!IsPixivHost(uri.Host))
        {
            return false;
        }

        string[] segments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length == 0)
        {
            return false;
        }

        // Legacy query-based links: member_illust.php?illust_id=123 and member.php?id=456
        if (string.Equals(segments[0], "member_illust.php", StringComparison.OrdinalIgnoreCase))
        {
            string? illustId = TryGetQueryParam(uri.Query, "illust_id");
            if (TryParsePositiveId(illustId, out long parsedArtworkId))
            {
                target = new PixivUrlTarget(PixivUrlKind.Artwork, NumericId: parsedArtworkId);
                return true;
            }

            return false;
        }

        if (string.Equals(segments[0], "member.php", StringComparison.OrdinalIgnoreCase))
        {
            string? userId = TryGetQueryParam(uri.Query, "id");
            if (TryParsePositiveId(userId, out long parsedArtistId))
            {
                target = new PixivUrlTarget(PixivUrlKind.Artist, NumericId: parsedArtistId);
                return true;
            }

            return false;
        }

        // Skip optional 2-letter or locale path prefix like /en/, /ja/, /zh-cn/
        int offset = 0;
        if (segments.Length >= 3 && IsLanguageSegment(segments[0]))
        {
            offset = 1;
        }

        if (segments.Length < offset + 2)
        {
            return false;
        }

        string section = segments[offset];
        string valueSegment = segments[offset + 1];

        if (string.Equals(section, "artworks", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParsePositiveId(valueSegment, out long artworkId))
            {
                target = new PixivUrlTarget(PixivUrlKind.Artwork, NumericId: artworkId);
                return true;
            }

            return false;
        }

        if (string.Equals(section, "users", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParsePositiveId(valueSegment, out long artistId))
            {
                target = new PixivUrlTarget(PixivUrlKind.Artist, NumericId: artistId);
                return true;
            }

            return false;
        }

        if (string.Equals(section, "tags", StringComparison.OrdinalIgnoreCase))
        {
            string decodedTag = Uri.UnescapeDataString(valueSegment).Trim();
            if (!string.IsNullOrWhiteSpace(decodedTag))
            {
                target = new PixivUrlTarget(PixivUrlKind.Tag, TagName: decodedTag);
                return true;
            }

            return false;
        }

        return false;
    }

    /// <summary>
    /// Normalizes a user-provided Favorite Tag input, accepting either a raw tag name
    /// or a pasted Pixiv tag URL (<c>pixiv.net/tags/{tag}/...</c>).
    /// </summary>
    public static string? NormalizeTagInput(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        string trimmed = input.Trim();
        if (TryParse(trimmed, out PixivUrlTarget? parsed) && parsed is { Kind: PixivUrlKind.Tag, TagName: not null })
        {
            return parsed.TagName.Trim();
        }

        return trimmed;
    }

    private static bool IsPixivHost(string host) =>
        string.Equals(host, "pixiv.net", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".pixiv.net", StringComparison.OrdinalIgnoreCase);

    private static bool IsLanguageSegment(string segment) =>
        segment.Length is 2 or 5
        && !string.Equals(segment, "artworks", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(segment, "users", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(segment, "tags", StringComparison.OrdinalIgnoreCase)
        && segment.All(static c => char.IsAsciiLetter(c) || c == '-');

    private static bool TryParsePositiveId(string? text, out long id)
    {
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) && parsed > 0)
        {
            id = parsed;
            return true;
        }

        id = 0;
        return false;
    }

    private static string? TryGetQueryParam(string query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        ReadOnlySpan<char> span = query.AsSpan();
        if (span.Length > 0 && span[0] == '?')
        {
            span = span[1..];
        }

        while (!span.IsEmpty)
        {
            int ampIndex = span.IndexOf('&');
            ReadOnlySpan<char> pair = ampIndex >= 0 ? span[..ampIndex] : span;
            span = ampIndex >= 0 ? span[(ampIndex + 1)..] : ReadOnlySpan<char>.Empty;

            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            ReadOnlySpan<char> paramKey = pair[..eqIndex];
            if (paramKey.Equals(key.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(eqIndex + 1)..].ToString());
            }
        }

        return null;
    }
}
