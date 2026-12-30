namespace Miharu.Core.MangaDex;

/// <summary>
/// Classified MangaDex URL target kind.
/// </summary>
public enum MangaDexUrlKind
{
    Manga = 0,
    Chapter = 1
}

/// <summary>
/// Parsed MangaDex URL result.
/// </summary>
public sealed record MangaDexUrlTarget(
    MangaDexUrlKind Kind,
    string Id,
    string CanonicalUrl);

/// <summary>
/// Pure parser for <c>mangadex.org/title/{uuid}</c> and <c>mangadex.org/chapter/{uuid}</c> URLs.
/// </summary>
public static class MangaDexUrlParser
{
    public static bool TryParse(string? rawUrl, out MangaDexUrlTarget? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim();
        string candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed.TrimStart('/')}";

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        if (!string.Equals(host, "mangadex.org", StringComparison.Ordinal) &&
            !host.EndsWith(".mangadex.org", StringComparison.Ordinal))
        {
            return false;
        }

        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (string.Equals(segments[i], "chapter", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(segments[i + 1], out Guid chapterGuid))
            {
                string id = chapterGuid.ToString("D");
                target = new MangaDexUrlTarget(
                    Kind: MangaDexUrlKind.Chapter,
                    Id: id,
                    CanonicalUrl: $"https://mangadex.org/chapter/{id}");
                return true;
            }

            if (string.Equals(segments[i], "title", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(segments[i + 1], out Guid mangaGuid))
            {
                string id = mangaGuid.ToString("D");
                target = new MangaDexUrlTarget(
                    Kind: MangaDexUrlKind.Manga,
                    Id: id,
                    CanonicalUrl: $"https://mangadex.org/title/{id}");
                return true;
            }
        }

        return false;
    }
}
