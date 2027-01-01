namespace Miharu.Desktop.Services;

/// <summary>
/// Abstraction over Velopack update checking, downloading, apply-and-restart, and release-notes retrieval.
/// </summary>
public interface IAppUpdateService
{
    string CurrentVersionLabel { get; }

    bool IsInstalled { get; }

    bool HasPendingUpdate { get; }

    bool IsUpdateDownloaded { get; }

    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    Task DownloadUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default);

    void ApplyDownloadedUpdateAndRestart();

    Task<string?> FetchReleaseNotesMarkdownAsync(string targetVersion, CancellationToken cancellationToken = default);
}
