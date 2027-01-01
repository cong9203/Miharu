using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Miharu.Core.Formatting;
using Velopack;
using Velopack.Sources;

namespace Miharu.Desktop.Services;

/// <summary>
/// Categorized result of checking GitHub Releases for a newer Velopack package.
/// </summary>
public enum UpdateCheckOutcome
{
    None = 0,
    UpToDate = 1,
    UpdateAvailable = 2,
    DevBuild = 3,
    Failed = 4
}

/// <summary>
/// Result of checking GitHub Releases for a newer Velopack package.
/// </summary>
public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string StatusMessage,
    string? TargetVersion = null,
    UpdateCheckOutcome Outcome = UpdateCheckOutcome.None,
    string? ReleaseNotesMarkdown = null);

/// <summary>
/// Lightweight Velopack GitHub Releases update coordinator that handles unpacked/development
/// runs gracefully without throwing.
/// </summary>
public sealed partial class AppUpdateService : IAppUpdateService
{
    public const string RepositoryUrl = "https://github.com/cong9203/Miharu";
    public const string GitHubReleasesApiBaseUrl = "https://api.github.com/repos/cong9203/Miharu/releases/tags/v";
    public const int MaxReleaseNotesResponseBytes = 256 * 1024;

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly UpdateManager? _updateManager;
    private readonly HttpClient _httpClient;
    private UpdateInfo? _pendingUpdate;

    public AppUpdateService()
        : this(SharedHttpClient)
    {
    }

    internal AppUpdateService(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;

        try
        {
            _updateManager = new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppUpdateService.Ctor", ex, "Failed to initialize Velopack UpdateManager.");
            _updateManager = null;
        }

        CurrentVersionLabel = ResolveCurrentVersionLabel();
    }

    public string CurrentVersionLabel { get; }

    public bool IsInstalled => _updateManager?.IsInstalled == true;

    public bool HasPendingUpdate => _pendingUpdate is not null;

    public bool IsUpdateDownloaded { get; private set; }

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex StrictSemVerRegex();

    /// <summary>
    /// Validates and normalizes a SemVer string (without leading <c>v</c> or build metadata)
    /// for safe GitHub Releases API and tag URL construction.
    /// </summary>
    public static bool TryValidateSemVerTag(string? version, out string cleanVersion)
    {
        cleanVersion = ChangelogParser.NormalizeVersion(version);
        if (string.IsNullOrEmpty(cleanVersion))
        {
            return false;
        }

        return StrictSemVerRegex().IsMatch(cleanVersion);
    }

    /// <summary>
    /// Checks GitHub Releases off the UI thread for a newer version of Miharu.
    /// </summary>
    public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsUpdateDownloaded = false;

            if (_updateManager is null || !_updateManager.IsInstalled)
            {
                _pendingUpdate = null;
                return new UpdateCheckResult(
                    IsUpdateAvailable: false,
                    StatusMessage: $"Running unpacked/development build ({CurrentVersionLabel}). Auto-updates are active in installed releases.",
                    Outcome: UpdateCheckOutcome.DevBuild);
            }

            try
            {
                UpdateInfo? update = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
                if (update is null)
                {
                    _pendingUpdate = null;
                    return new UpdateCheckResult(
                        IsUpdateAvailable: false,
                        StatusMessage: $"Miharu {CurrentVersionLabel} is up to date.",
                        Outcome: UpdateCheckOutcome.UpToDate);
                }

                _pendingUpdate = update;
                string targetVersion = $"v{update.TargetFullRelease.Version}";
                string? notesMarkdown = string.IsNullOrWhiteSpace(update.TargetFullRelease.NotesMarkdown)
                    ? null
                    : update.TargetFullRelease.NotesMarkdown.Trim();
                return new UpdateCheckResult(
                    IsUpdateAvailable: true,
                    StatusMessage: $"Update available: {targetVersion}",
                    TargetVersion: targetVersion,
                    Outcome: UpdateCheckOutcome.UpdateAvailable,
                    ReleaseNotesMarkdown: notesMarkdown);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("AppUpdateService.CheckForUpdatesAsync", ex);
                _pendingUpdate = null;
                return new UpdateCheckResult(
                    IsUpdateAvailable: false,
                    StatusMessage: FormatUpdateError(ex),
                    Outcome: UpdateCheckOutcome.Failed);
            }
        }, cancellationToken);

    /// <summary>
    /// Returns incoming release notes markdown from Velopack's cached metadata when available,
    /// falling back to a bounded, zero-reflection GitHub Releases API fetch for the validated SemVer tag.
    /// </summary>
    public async Task<string?> FetchReleaseNotesMarkdownAsync(string targetVersion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateSemVerTag(targetVersion, out string cleanVersion))
        {
            return null;
        }

        UpdateInfo? pending = _pendingUpdate;
        if (pending is not null &&
            string.Equals(
                ChangelogParser.NormalizeVersion(pending.TargetFullRelease.Version.ToString()),
                cleanVersion,
                StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(pending.TargetFullRelease.NotesMarkdown))
        {
            return pending.TargetFullRelease.NotesMarkdown.Trim();
        }

        try
        {
            string url = string.Concat(GitHubReleasesApiBaseUrl, cleanVersion);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Miharu", CurrentVersionLabel));

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is > MaxReleaseNotesResponseBytes)
            {
                CrashLogger.LogMessage(
                    "WARN",
                    "AppUpdateService.FetchReleaseNotesMarkdownAsync",
                    $"Skipped oversized release notes response ({response.Content.Headers.ContentLength} bytes) for v{cleanVersion}.");
                return null;
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            string? json = await ReadBoundedUtf8Async(stream, MaxReleaseNotesResponseBytes, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("body", out JsonElement bodyElement) &&
                bodyElement.ValueKind == JsonValueKind.String)
            {
                string? body = bodyElement.GetString();
                return string.IsNullOrWhiteSpace(body) ? null : body.Trim();
            }

            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppUpdateService.FetchReleaseNotesMarkdownAsync", ex, $"Tag=v{cleanVersion}");
            return null;
        }
    }

    private static async Task<string?> ReadBoundedUtf8Async(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream(Math.Min(maxBytes, 8192));
        byte[] buffer = new byte[8192];
        int totalBytes = 0;

        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalBytes += read;
            if (totalBytes > maxBytes)
            {
                CrashLogger.LogMessage(
                    "WARN",
                    "AppUpdateService.ReadBoundedUtf8Async",
                    $"Aborted release notes stream exceeding {maxBytes} bytes.");
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    /// <summary>
    /// Converts raw network or Velopack exceptions into concise, user-friendly status messages
    /// without exposing raw HTTP status lines or stack details.
    /// </summary>
    public static string FormatUpdateError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (FindInnerException<HttpRequestException>(exception) is { } httpEx)
        {
            if (httpEx.StatusCode == HttpStatusCode.NotFound ||
                httpEx.Message.Contains("404", StringComparison.Ordinal))
            {
                return "No published release was found yet for this update channel.";
            }

            if (httpEx.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return "GitHub rate limit reached. Please try again in a few minutes.";
            }

            return "Unable to reach GitHub Releases. Check your internet connection and try again.";
        }

        if (FindInnerException<SocketException>(exception) is not null ||
            exception is TaskCanceledException or TimeoutException)
        {
            return "Unable to reach GitHub Releases. Check your internet connection and try again.";
        }

        if (exception.Message.Contains("404", StringComparison.Ordinal) ||
            exception.Message.Contains("Not Found", StringComparison.OrdinalIgnoreCase))
        {
            return "No published release was found yet for this update channel.";
        }

        return "Could not complete the update check right now. Please try again later.";
    }

    private static TException? FindInnerException<TException>(Exception exception)
        where TException : Exception
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is TException matched)
            {
                return matched;
            }

            current = current.InnerException;
        }

        return null;
    }

    /// <summary>
    /// Downloads the pending update package off the UI thread and reports progress (<c>0..100</c>).
    /// Call <see cref="ApplyDownloadedUpdateAndRestart"/> once downloaded to restart and apply.
    /// </summary>
    public Task DownloadUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        UpdateInfo? pending = _pendingUpdate;
        if (pending is null || _updateManager is null || !_updateManager.IsInstalled)
        {
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            await _updateManager.DownloadUpdatesAsync(pending, progress, cancellationToken).ConfigureAwait(false);
            IsUpdateDownloaded = true;
        }, cancellationToken);
    }

    /// <summary>
    /// Applies an already-downloaded Velopack update and restarts Miharu.
    /// </summary>
    public void ApplyDownloadedUpdateAndRestart()
    {
        UpdateInfo? pending = _pendingUpdate;
        if (pending is null || _updateManager is null || !_updateManager.IsInstalled || !IsUpdateDownloaded)
        {
            return;
        }

        _updateManager.ApplyUpdatesAndRestart(pending);
    }

    private string ResolveCurrentVersionLabel()
    {
        if (_updateManager?.CurrentVersion is not null)
        {
            return _updateManager.CurrentVersion.ToString().TrimStart('v', 'V');
        }

        string? informational = typeof(AppUpdateService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plusIndex = informational.IndexOf('+');
            string clean = plusIndex > 0 ? informational[..plusIndex] : informational;
            return clean.TrimStart('v', 'V');
        }

        return "0.7.0";
    }
}
