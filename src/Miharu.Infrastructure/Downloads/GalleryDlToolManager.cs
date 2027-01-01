using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Manages the on-demand <c>gallery-dl.exe</c> sidecar binary under
/// <c>%LocalAppData%\Miharu\tools\gallery-dl.exe</c> via official <c>mikf/gallery-dl</c>
/// Codeberg Releases (never bundled with Miharu's installer).
/// </summary>
public sealed class GalleryDlToolManager : IGalleryDlToolManager, IDisposable
{
    public const string RepositoryUrl = "https://codeberg.org/mikf/gallery-dl";
    public const string LatestReleaseApiUrl = "https://codeberg.org/api/v1/repos/mikf/gallery-dl/releases/latest";
    public static string UserAgentVersion { get; } = ResolveUserAgentVersion();
    private const long MinValidExecutableBytes = 1024L * 1024L;

    private static string ResolveUserAgentVersion()
    {
        string? info = typeof(GalleryDlToolManager).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIndex = info.IndexOf('+');
            string clean = (plusIndex > 0 ? info[..plusIndex] : info).TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return clean;
            }
        }

        return "0.7.0";
    }

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly Lock _cacheLock = new();
    private bool _hasCachedSignature;
    private long _cachedFileLength;
    private DateTime _cachedLastWriteUtc;
    private string? _cachedVersion;
    private bool _disposed;

    public GalleryDlToolManager(string? executablePath = null, HttpClient? httpClient = null)
    {
        ExecutablePath = string.IsNullOrWhiteSpace(executablePath)
            ? GetDefaultExecutablePath()
            : Path.GetFullPath(executablePath);

        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public string ExecutablePath { get; }

    public bool IsInstalled => TryGetFileSignature(out _, out _);

    public GalleryDlToolStatus GetQuickInstalledStatus()
    {
        if (!TryGetFileSignature(out long length, out DateTime lastWriteUtc))
        {
            ClearVersionCache();
            return new GalleryDlToolStatus(
                State: GalleryDlInstallState.NotInstalled,
                InstalledVersion: null,
                LatestVersion: null,
                DownloadUrl: null,
                StatusMessage: "Not installed.");
        }

        string? cachedVersion = TryGetCachedVersion(length, lastWriteUtc);
        string statusMessage = string.IsNullOrWhiteSpace(cachedVersion)
            ? "Installed."
            : $"Installed (v{cachedVersion}).";

        return new GalleryDlToolStatus(
            State: GalleryDlInstallState.UpToDate,
            InstalledVersion: cachedVersion,
            LatestVersion: null,
            DownloadUrl: null,
            StatusMessage: statusMessage);
    }

    public static string GetDefaultExecutablePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Miharu", "tools", "gallery-dl.exe");
    }

    public async Task<GalleryDlToolStatus> GetInstalledStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetFileSignature(out long length, out DateTime lastWriteUtc))
        {
            ClearVersionCache();
            return new GalleryDlToolStatus(
                State: GalleryDlInstallState.NotInstalled,
                InstalledVersion: null,
                LatestVersion: null,
                DownloadUrl: null,
                StatusMessage: "Not installed.");
        }

        string? installedVersion = TryGetCachedVersion(length, lastWriteUtc);
        if (string.IsNullOrWhiteSpace(installedVersion))
        {
            installedVersion = await TryReadInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(installedVersion) &&
                TryGetFileSignature(out long currentLength, out DateTime currentWriteUtc))
            {
                SetVersionCache(currentLength, currentWriteUtc, installedVersion);
            }
        }

        string versionLabel = string.IsNullOrWhiteSpace(installedVersion) ? "Installed" : $"v{installedVersion}";
        return new GalleryDlToolStatus(
            State: GalleryDlInstallState.UpToDate,
            InstalledVersion: installedVersion,
            LatestVersion: null,
            DownloadUrl: null,
            StatusMessage: $"Installed ({versionLabel}).");
    }

    public async Task<GalleryDlToolStatus> CheckLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        string? installedVersion = null;
        if (TryGetFileSignature(out long length, out DateTime lastWriteUtc))
        {
            installedVersion = TryGetCachedVersion(length, lastWriteUtc)
                ?? await TryReadInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(installedVersion) &&
                TryGetFileSignature(out long curLen, out DateTime curWrite))
            {
                SetVersionCache(curLen, curWrite, installedVersion);
            }
        }
        else
        {
            ClearVersionCache();
        }

        try
        {
            (string latestVersion, string downloadUrl) = await FetchLatestReleaseAsync(cancellationToken).ConfigureAwait(false);

            if (!IsInstalled)
            {
                return new GalleryDlToolStatus(
                    State: GalleryDlInstallState.NotInstalled,
                    InstalledVersion: null,
                    LatestVersion: latestVersion,
                    DownloadUrl: downloadUrl,
                    StatusMessage: $"Not installed. Latest release: v{latestVersion}.");
            }

            bool updateAvailable = IsNewerVersion(installedVersion, latestVersion);
            return updateAvailable
                ? new GalleryDlToolStatus(
                    State: GalleryDlInstallState.UpdateAvailable,
                    InstalledVersion: installedVersion,
                    LatestVersion: latestVersion,
                    DownloadUrl: downloadUrl,
                    StatusMessage: $"Update available: v{installedVersion ?? "?"} -> v{latestVersion}.")
                : new GalleryDlToolStatus(
                    State: GalleryDlInstallState.UpToDate,
                    InstalledVersion: installedVersion,
                    LatestVersion: latestVersion,
                    DownloadUrl: downloadUrl,
                    StatusMessage: $"Up to date (v{installedVersion ?? latestVersion}).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            string message = FormatNetworkError(ex);
            return new GalleryDlToolStatus(
                State: IsInstalled ? GalleryDlInstallState.UpToDate : GalleryDlInstallState.NotInstalled,
                InstalledVersion: installedVersion,
                LatestVersion: null,
                DownloadUrl: null,
                StatusMessage: message);
        }
    }

    public async Task<GalleryDlToolStatus> DownloadOrUpdateAsync(
        IProgress<double>? progress = null,
        Func<bool>? hasActiveGalleryDlJobs = null,
        CancellationToken cancellationToken = default)
    {
        if (hasActiveGalleryDlJobs?.Invoke() == true)
        {
            throw new InvalidOperationException(
                "Pause or wait for active Hitomi.la / gallery-dl downloads before updating gallery-dl.exe.");
        }

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (hasActiveGalleryDlJobs?.Invoke() == true)
            {
                throw new InvalidOperationException(
                    "Pause or wait for active Hitomi.la / gallery-dl downloads before updating gallery-dl.exe.");
            }

            (string latestVersion, string downloadUrl) = await FetchLatestReleaseAsync(cancellationToken).ConfigureAwait(false);

            string? directory = Path.GetDirectoryName(ExecutablePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = $"{ExecutablePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Miharu", UserAgentVersion));

                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                response.EnsureSuccessStatusCode();

                long? contentLength = response.Content.Headers.ContentLength;
                long totalRead = 0;

                await using (Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var fileStream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 64 * 1024,
                    useAsync: true))
                {
                    byte[] buffer = new byte[64 * 1024];
                    int read;
                    while ((read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        totalRead += read;

                        if (contentLength is > 0)
                        {
                            double percent = Math.Clamp((double)totalRead / contentLength.Value * 100.0, 0.0, 100.0);
                            progress?.Report(percent);
                        }
                    }

                    await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                ValidateWindowsPeExecutable(tempPath, totalRead);

                // Final active-job guard right before atomic swap.
                if (hasActiveGalleryDlJobs?.Invoke() == true)
                {
                    throw new InvalidOperationException(
                        "Cannot replace gallery-dl.exe while a gallery-dl download is active.");
                }

                File.Move(tempPath, ExecutablePath, overwrite: true);
                ClearVersionCache();
                progress?.Report(100.0);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }

            string? verifiedVersion = await TryReadInstalledVersionAsync(cancellationToken).ConfigureAwait(false)
                ?? latestVersion;
            if (TryGetFileSignature(out long newLen, out DateTime newWrite) &&
                !string.IsNullOrWhiteSpace(verifiedVersion))
            {
                SetVersionCache(newLen, newWrite, verifiedVersion);
            }

            return new GalleryDlToolStatus(
                State: GalleryDlInstallState.UpToDate,
                InstalledVersion: verifiedVersion,
                LatestVersion: latestVersion,
                DownloadUrl: downloadUrl,
                StatusMessage: $"Installed gallery-dl v{verifiedVersion}.");
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public static bool IsNewerVersion(string? installedVersion, string? latestVersion)
    {
        if (string.IsNullOrWhiteSpace(latestVersion))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(installedVersion))
        {
            return true;
        }

        string normInstalled = NormalizeVersionString(installedVersion);
        string normLatest = NormalizeVersionString(latestVersion);

        if (TryParseComparableVersion(normInstalled, out Version? vInstalled) &&
            TryParseComparableVersion(normLatest, out Version? vLatest))
        {
            return vLatest > vInstalled;
        }

        return !string.Equals(normInstalled, normLatest, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _operationGate.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<(string Version, string DownloadUrl)> FetchLatestReleaseAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Miharu", UserAgentVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await ParseLatestReleasePayloadAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<(string Version, string DownloadUrl)> ParseLatestReleasePayloadAsync(
        Stream jsonStream,
        CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        JsonElement root = doc.RootElement;

        string tagName = root.TryGetProperty("tag_name", out JsonElement tagEl) && tagEl.ValueKind == JsonValueKind.String
            ? NormalizeVersionString(tagEl.GetString() ?? string.Empty)
            : string.Empty;

        string? exactAssetUrl = null;
        string? fallbackAssetUrl = null;

        if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetsEl.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString()
                    : null;
                string? url = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String
                    ? urlEl.GetString()
                    : null;

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                // Match the x64 standalone executable strictly; ignore gallery-dl_x86.exe, .sig, and .bin assets.
                if (string.Equals(name, "gallery-dl.exe", StringComparison.OrdinalIgnoreCase))
                {
                    exactAssetUrl = url;
                    break;
                }

                if (string.Equals(name, "gallery-dl_windows.exe", StringComparison.OrdinalIgnoreCase))
                {
                    fallbackAssetUrl = url;
                }
            }
        }

        string? resolvedUrl = exactAssetUrl ?? fallbackAssetUrl;
        if (string.IsNullOrWhiteSpace(resolvedUrl))
        {
            throw new InvalidDataException("Latest mikf/gallery-dl Codeberg release does not contain a gallery-dl.exe Windows x64 asset.");
        }

        return (string.IsNullOrWhiteSpace(tagName) ? "latest" : tagName, resolvedUrl);
    }

    private async Task<string?> TryReadInstalledVersionAsync(CancellationToken cancellationToken)
    {
        if (!IsInstalled)
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var startInfo = new ProcessStartInfo
            {
                FileName = ExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.ArgumentList.Add("--version");
            startInfo.Environment["PYTHONUTF8"] = "1";
            startInfo.Environment["PYTHONIOENCODING"] = "utf-8";

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            using CancellationTokenRegistration killReg = timeoutCts.Token.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Best-effort cleanup on version check timeout.
                }
            });

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            Task stderrDrainTask = Task.Run(async () =>
            {
                char[] scratch = new char[1024];
                try
                {
                    while (await process.StandardError.ReadAsync(scratch, timeoutCts.Token).ConfigureAwait(false) > 0)
                    {
                    }
                }
                catch
                {
                    // Ignore stream close/cancel.
                }
            }, CancellationToken.None);

            string output = await stdoutTask.ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            try
            {
                await stderrDrainTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore drain shutdown timeout.
            }

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            string firstLine = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            return NormalizeVersionString(firstLine);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static void ValidateWindowsPeExecutable(string filePath, long totalBytes)
    {
        if (totalBytes < MinValidExecutableBytes)
        {
            throw new InvalidDataException("Downloaded gallery-dl.exe file is smaller than expected and may be incomplete.");
        }

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[2];
        if (fs.Read(header) < 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
        {
            throw new InvalidDataException("Downloaded file is not a valid Windows executable.");
        }
    }

    private static string NormalizeVersionString(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("gallery-dl", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["gallery-dl".Length..].Trim();
        }

        return trimmed.TrimStart('v', 'V').Trim();
    }

    private static bool TryParseComparableVersion(string text, out Version? version)
    {
        string clean = text;
        int dashIndex = clean.IndexOf('-');
        if (dashIndex > 0)
        {
            clean = clean[..dashIndex];
        }

        int spaceIndex = clean.IndexOf(' ');
        if (spaceIndex > 0)
        {
            clean = clean[..spaceIndex];
        }

        return Version.TryParse(clean, out version);
    }

    private static string FormatNetworkError(Exception ex)
    {
        if (ex is HttpRequestException httpEx)
        {
            if (httpEx.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return "Codeberg API rate limit reached. Try again in a few minutes.";
            }

            return "Unable to reach Codeberg Releases. Check your internet connection.";
        }

        return ex.Message;
    }

    private bool TryGetFileSignature(out long length, out DateTime lastWriteUtc)
    {
        try
        {
            var info = new FileInfo(ExecutablePath);
            if (!info.Exists || info.Length <= 0)
            {
                length = 0;
                lastWriteUtc = default;
                return false;
            }

            length = info.Length;
            lastWriteUtc = info.LastWriteTimeUtc;
            return true;
        }
        catch
        {
            length = 0;
            lastWriteUtc = default;
            return false;
        }
    }

    private string? TryGetCachedVersion(long length, DateTime lastWriteUtc)
    {
        lock (_cacheLock)
        {
            if (_hasCachedSignature &&
                _cachedFileLength == length &&
                _cachedLastWriteUtc == lastWriteUtc &&
                !string.IsNullOrWhiteSpace(_cachedVersion))
            {
                return _cachedVersion;
            }

            return null;
        }
    }

    private void SetVersionCache(long length, DateTime lastWriteUtc, string version)
    {
        lock (_cacheLock)
        {
            _hasCachedSignature = true;
            _cachedFileLength = length;
            _cachedLastWriteUtc = lastWriteUtc;
            _cachedVersion = version;
        }
    }

    private void ClearVersionCache()
    {
        lock (_cacheLock)
        {
            _hasCachedSignature = false;
            _cachedFileLength = 0;
            _cachedLastWriteUtc = default;
            _cachedVersion = null;
        }
    }

    private static HttpClient CreateDefaultHttpClient() => new()
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}
