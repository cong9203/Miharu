namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Endpoints, OAuth parameters, and standard HTTP headers for Pixiv App API, Web AJAX, and CDN streaming.
/// </summary>
public static class PixivApiConstants
{
    public const string OAuthTokenUrl = "https://oauth.secure.pixiv.net/auth/token";
    public const string AppApiBaseUrl = "https://app-api.pixiv.net";
    public const string WebBaseUrl = "https://www.pixiv.net";

    public const string AppApiReferer = "https://app-api.pixiv.net/";
    public const string WebReferer = "https://www.pixiv.net/";

    public const string ClientId = "MOBrBDS8blbauoSck0ZfDbtuzpyT";
    public const string ClientSecret = "lsACyCD94FhDUtGTXi3QzcFE2uU1hqtDaKeqrdwj";
    public const string HashSalt = "28c1fdd170a5204386cb1313c7077b34f83e4aaf4aa829ce78c231e05b0bae2c";

    public const string AppUserAgent = "PixivAndroidApp/5.0.234 (Android 11; Pixel 5)";
    public const string WebUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
}
