using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace Miharu.Desktop.Services;

/// <summary>
/// Result of checking GitHub Releases for a newer Velopack package.
/// </summary>
public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string StatusMessage,
    string? TargetVersion = null);

/// <summary>
/// Lightweight Velopack GitHub Releases update coordinator that handles unpacked/development
/// runs gracefully without throwing.
/// </summary>
public sealed class AppUpdateService
{
    public const string RepositoryUrl = "https://github.com/cong9203/Miharu";

    private readonly UpdateManager _updateManager;
    private UpdateInfo? _pendingUpdate;

    public AppUpdateService()
    {
        _updateManager = new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
        CurrentVersionLabel = ResolveCurrentVersionLabel();
    }

    public string CurrentVersionLabel { get; }

    public bool IsInstalled => _updateManager.IsInstalled;

    public bool HasPendingUpdate => _pendingUpdate is not null;

    /// <summary>
    /// Checks GitHub Releases off the UI thread for a newer version of Miharu.
    /// </summary>
    public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_updateManager.IsInstalled)
            {
                _pendingUpdate = null;
                return new UpdateCheckResult(
                    IsUpdateAvailable: false,
                    StatusMessage: $"Running unpacked/development build ({CurrentVersionLabel}). Auto-updates are active in installed releases.");
            }

            try
            {
                UpdateInfo? update = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
                if (update is null)
                {
                    _pendingUpdate = null;
                    return new UpdateCheckResult(
                        IsUpdateAvailable: false,
                        StatusMessage: $"Miharu {CurrentVersionLabel} is up to date.");
                }

                _pendingUpdate = update;
                string targetVersion = $"v{update.TargetFullRelease.Version}";
                return new UpdateCheckResult(
                    IsUpdateAvailable: true,
                    StatusMessage: $"Update available: {targetVersion}",
                    TargetVersion: targetVersion);
            }
            catch (Exception ex)
            {
                _pendingUpdate = null;
                return new UpdateCheckResult(
                    IsUpdateAvailable: false,
                    StatusMessage: $"Could not check for updates: {ex.Message}");
            }
        }, cancellationToken);

    /// <summary>
    /// Downloads the pending update package off the UI thread and restarts Miharu to apply it.
    /// </summary>
    public Task DownloadAndApplyUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        UpdateInfo? pending = _pendingUpdate;
        if (pending is null || !_updateManager.IsInstalled)
        {
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            await _updateManager.DownloadUpdatesAsync(pending, progress, cancellationToken).ConfigureAwait(false);
            _updateManager.ApplyUpdatesAndRestart(pending);
        }, cancellationToken);
    }

    private string ResolveCurrentVersionLabel()
    {
        if (_updateManager.CurrentVersion is not null)
        {
            return $"v{_updateManager.CurrentVersion}";
        }

        string? informational = typeof(AppUpdateService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plusIndex = informational.IndexOf('+');
            string clean = plusIndex > 0 ? informational[..plusIndex] : informational;
            return clean.StartsWith('v') ? clean : $"v{clean}";
        }

        return "v0.1.0";
    }
}
