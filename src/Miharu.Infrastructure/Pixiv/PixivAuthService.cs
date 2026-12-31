using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Exception thrown when a Pixiv API request requires authentication or fails with an API/network error.
/// </summary>
public sealed class PixivApiException : Exception
{
    public PixivApiException(string message, bool isAuthenticationRequired = false, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        IsAuthenticationRequired = isAuthenticationRequired;
        StatusCode = statusCode;
    }

    public bool IsAuthenticationRequired { get; }
    public int? StatusCode { get; }
}

/// <summary>
/// Manages Pixiv OAuth Refresh Token exchange, validation, and transparent single-flight access-token renewal.
/// </summary>
public sealed class PixivAuthService : IPixivAuthService, IDisposable
{
    private static readonly TimeSpan ExpirySafetyMargin = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Action<string>? _onRefreshTokenRotated;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private string _refreshToken = string.Empty;
    private PixivAuthSession? _session;
    private long _credentialGeneration;
    private bool _disposed;

    public PixivAuthService(
        HttpClient? httpClient = null,
        Action<string>? onRefreshTokenRotated = null)
    {
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        _onRefreshTokenRotated = onRefreshTokenRotated;
    }

    public bool HasRefreshToken => !string.IsNullOrWhiteSpace(_refreshToken);

    public string? CurrentUserName => _session?.UserName;

    public void ConfigureRefreshToken(string? refreshToken)
    {
        string normalized = refreshToken?.Trim() ?? string.Empty;
        _refreshLock.Wait();
        try
        {
            if (string.Equals(_refreshToken, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _credentialGeneration++;
            _refreshToken = normalized;
            _session = null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public void InvalidateAccessToken()
    {
        _refreshLock.Wait();
        try
        {
            _credentialGeneration++;
            _session = null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task<PixivAuthValidationResult> ValidateRefreshTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        string normalized = refreshToken?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized))
        {
            ConfigureRefreshToken(string.Empty);
            return new PixivAuthValidationResult(
                IsValid: false,
                UserName: null,
                UserId: null,
                UpdatedRefreshToken: null,
                ErrorMessage: "Enter a Pixiv OAuth refresh token first.");
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (PixivAuthSession? session, string? error) = await ExchangeRefreshTokenCoreAsync(normalized, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return new PixivAuthValidationResult(
                    IsValid: false,
                    UserName: null,
                    UserId: null,
                    UpdatedRefreshToken: null,
                    ErrorMessage: error ?? "Invalid or expired refresh token.");
            }

            _refreshToken = session.RefreshToken;
            _session = session;
            if (!string.Equals(normalized, session.RefreshToken, StringComparison.Ordinal))
            {
                _onRefreshTokenRotated?.Invoke(session.RefreshToken);
            }

            return new PixivAuthValidationResult(
                IsValid: true,
                UserName: session.UserName,
                UserId: session.UserId,
                UpdatedRefreshToken: session.RefreshToken,
                ErrorMessage: null);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        PixivAuthSession? current = _session;
        if (current is not null && current.ExpiresAtUtc > DateTimeOffset.UtcNow + ExpirySafetyMargin)
        {
            return current.AccessToken;
        }

        if (string.IsNullOrWhiteSpace(_refreshToken))
        {
            throw new PixivApiException(
                "Sign in with a Pixiv OAuth Refresh Token in Settings to browse Pixiv online.",
                isAuthenticationRequired: true);
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            current = _session;
            if (current is not null && current.ExpiresAtUtc > DateTimeOffset.UtcNow + ExpirySafetyMargin)
            {
                return current.AccessToken;
            }

            string tokenToUse = _refreshToken;
            if (string.IsNullOrWhiteSpace(tokenToUse))
            {
                throw new PixivApiException(
                    "Sign in with a Pixiv OAuth Refresh Token in Settings to browse Pixiv online.",
                    isAuthenticationRequired: true);
            }

            long generationAtStart = _credentialGeneration;
            (PixivAuthSession? session, string? error) = await ExchangeRefreshTokenCoreAsync(tokenToUse, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                throw new PixivApiException(
                    error ?? "Pixiv authentication failed. Check your Refresh Token in Settings.",
                    isAuthenticationRequired: true);
            }

            if (generationAtStart != _credentialGeneration || string.IsNullOrWhiteSpace(_refreshToken))
            {
                throw new PixivApiException(
                    "Sign in with a Pixiv OAuth Refresh Token in Settings to browse Pixiv online.",
                    isAuthenticationRequired: true);
            }

            _session = session;
            if (!string.Equals(_refreshToken, session.RefreshToken, StringComparison.Ordinal))
            {
                _refreshToken = session.RefreshToken;
                _onRefreshTokenRotated?.Invoke(session.RefreshToken);
            }

            return session.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<(PixivAuthSession? Session, string? ErrorMessage)> ExchangeRefreshTokenCoreAsync(
        string refreshToken,
        CancellationToken cancellationToken)
    {
        string clientTime = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss+00:00", CultureInfo.InvariantCulture);
        string clientHash = ComputeClientHash(clientTime);

        using var request = new HttpRequestMessage(HttpMethod.Post, PixivApiConstants.OAuthTokenUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", PixivApiConstants.AppUserAgent);
        request.Headers.TryAddWithoutValidation("X-Client-Time", clientTime);
        request.Headers.TryAddWithoutValidation("X-Client-Hash", clientHash);
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));
        request.Content = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("client_id", PixivApiConstants.ClientId),
            new KeyValuePair<string, string>("client_secret", PixivApiConstants.ClientSecret),
            new KeyValuePair<string, string>("grant_type", "refresh_token"),
            new KeyValuePair<string, string>("refresh_token", refreshToken),
            new KeyValuePair<string, string>("include_policy", "true")
        ]);

        try
        {
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string conciseError = ExtractOAuthErrorMessage(body, (int)response.StatusCode);
                return (null, conciseError);
            }

            return ParseOAuthResponse(body, refreshToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return (null, "Connection to Pixiv timed out.");
        }
        catch (HttpRequestException)
        {
            return (null, "Could not reach Pixiv. Check your internet connection.");
        }
        catch (JsonException)
        {
            return (null, "Unexpected response from Pixiv OAuth.");
        }
    }

    internal static string ComputeClientHash(string clientTime)
    {
        byte[] inputBytes = Encoding.UTF8.GetBytes(clientTime + PixivApiConstants.HashSalt);
        byte[] hashBytes = MD5.HashData(inputBytes);
        return Convert.ToHexStringLower(hashBytes);
    }

    private static (PixivAuthSession? Session, string? ErrorMessage) ParseOAuthResponse(string json, string fallbackRefreshToken)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("response", out JsonElement wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            root = wrapped;
        }

        string accessToken = root.TryGetProperty("access_token", out JsonElement atProp) ? atProp.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return (null, "Pixiv did not return an access token.");
        }

        string nextRefreshToken = root.TryGetProperty("refresh_token", out JsonElement rtProp) && !string.IsNullOrWhiteSpace(rtProp.GetString())
            ? rtProp.GetString()!.Trim()
            : fallbackRefreshToken;

        int expiresInSeconds = root.TryGetProperty("expires_in", out JsonElement expProp) && expProp.TryGetInt32(out int parsedExp) && parsedExp > 0
            ? parsedExp
            : 3600;

        long userId = 0;
        string userName = "Pixiv User";
        string userAccount = string.Empty;

        if (root.TryGetProperty("user", out JsonElement userObj) && userObj.ValueKind == JsonValueKind.Object)
        {
            if (userObj.TryGetProperty("id", out JsonElement idProp))
            {
                if (idProp.ValueKind == JsonValueKind.String)
                {
                    _ = long.TryParse(idProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out userId);
                }
                else if (idProp.ValueKind == JsonValueKind.Number)
                {
                    _ = idProp.TryGetInt64(out userId);
                }
            }

            if (userObj.TryGetProperty("name", out JsonElement nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString()))
            {
                userName = nameProp.GetString()!;
            }

            if (userObj.TryGetProperty("account", out JsonElement accProp) && !string.IsNullOrWhiteSpace(accProp.GetString()))
            {
                userAccount = accProp.GetString()!;
            }
        }

        var session = new PixivAuthSession(
            AccessToken: accessToken,
            RefreshToken: nextRefreshToken,
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddSeconds(expiresInSeconds),
            UserId: userId,
            UserName: userName,
            UserAccount: userAccount);

        return (session, null);
    }

    private static string ExtractOAuthErrorMessage(string body, int statusCode)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("errors", out JsonElement errors)
                    && errors.TryGetProperty("system", out JsonElement sys)
                    && sys.TryGetProperty("message", out JsonElement msg)
                    && !string.IsNullOrWhiteSpace(msg.GetString()))
                {
                    return msg.GetString()!;
                }

                if (root.TryGetProperty("error", out JsonElement errProp) && errProp.ValueKind == JsonValueKind.String)
                {
                    string? err = errProp.GetString();
                    if (string.Equals(err, "invalid_grant", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Invalid or expired refresh token.";
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to status code message.
        }

        return statusCode switch
        {
            400 or 401 => "Invalid or expired refresh token.",
            403 => "Access denied by Pixiv OAuth.",
            429 => "Rate limited by Pixiv. Try again shortly.",
            _ => $"Pixiv OAuth failed (HTTP {statusCode})."
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshLock.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
