using System.Globalization;
using Miharu.Core.Downloads;
using Miharu.Core.Pixiv;
using Miharu.Infrastructure.Downloads;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight desktop bridge connecting <see cref="DownloadQueueService"/> to all Pixiv browse
/// and artwork detail ViewModels so cards and detail pages can enqueue downloads and reflect
/// live queued/downloading/completed highlights without leaking per-card event subscriptions.
/// </summary>
public sealed class PixivDownloadBridge : IDisposable
{
    private readonly DownloadQueueService _queueService;
    private Action? _navigateToDownloader;
    private bool _disposed;

    public PixivDownloadBridge(DownloadQueueService queueService)
    {
        ArgumentNullException.ThrowIfNull(queueService);
        _queueService = queueService;
        _queueService.JobsChanged += OnQueueJobsChanged;
        _queueService.JobUpdated += OnQueueJobUpdated;
    }

    public event EventHandler? PixivDownloadStatesChanged;

    public void AttachNavigateToDownloader(Action navigateToDownloader)
    {
        _navigateToDownloader = navigateToDownloader;
    }

    public DownloadJobStatus? GetArtworkDownloadStatus(long artworkId) =>
        _queueService.GetPixivArtworkStatus(artworkId);

    /// <summary>
    /// Enqueues a Pixiv artwork directly into <see cref="DownloadQueueService"/>.
    /// If the artwork is already actively queued/downloading/paused/packaging, navigates to
    /// <c>Downloader</c> instead of creating a duplicate job.
    /// </summary>
    public async Task EnqueuePixivArtworkAsync(
        PixivArtwork? artwork,
        long artworkId,
        string? title = null,
        string? artistName = null,
        int? pageCount = null)
    {
        long id = artwork?.Id ?? artworkId;
        if (id <= 0)
        {
            return;
        }

        string idText = id.ToString(CultureInfo.InvariantCulture);
        string canonicalUrl = $"https://www.pixiv.net/artworks/{idText}";

        if (_queueService.FindActiveJobByUrl(canonicalUrl) is not null)
        {
            _navigateToDownloader?.Invoke();
            return;
        }

        string resolvedTitle = !string.IsNullOrWhiteSpace(artwork?.Title)
            ? artwork.Title.Trim()
            : (!string.IsNullOrWhiteSpace(title) ? title.Trim() : $"Pixiv Artwork #{idText}");
        string? resolvedArtist = !string.IsNullOrWhiteSpace(artwork?.Artist?.Name)
            ? artwork.Artist.Name.Trim()
            : (!string.IsNullOrWhiteSpace(artistName) ? artistName.Trim() : null);
        int? resolvedPages = artwork is not null
            ? Math.Max(1, artwork.PageCount)
            : (pageCount is > 0 ? pageCount : null);

        IReadOnlyList<string>? tags = artwork?.Tags is { Count: > 0 }
            ? artwork.Tags
                .Select(static t => !string.IsNullOrWhiteSpace(t.TranslatedName) ? t.TranslatedName.Trim() : t.Name.Trim())
                .Where(static t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
            : null;

        var classified = new ClassifiedDownloadUrl(
            SourceKind: DownloadSourceKind.Pixiv,
            CanonicalUrl: canonicalUrl,
            SiteName: "Pixiv",
            ExternalItemId: idText,
            InitialTitle: resolvedTitle);

        try
        {
            await _queueService.EnqueueAsync(
                classified: classified,
                titleOverride: resolvedTitle,
                artistOverride: resolvedArtist,
                totalPagesOverride: resolvedPages,
                tagsOverride: tags).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivDownloadBridge.EnqueuePixivArtworkAsync", ex, $"ArtworkId={id}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queueService.JobsChanged -= OnQueueJobsChanged;
        _queueService.JobUpdated -= OnQueueJobUpdated;
    }

    private void OnQueueJobsChanged(object? sender, EventArgs e) =>
        PixivDownloadStatesChanged?.Invoke(this, EventArgs.Empty);

    private void OnQueueJobUpdated(object? sender, DownloadJobUpdateEventArgs e)
    {
        if (e.Job.SourceKind == DownloadSourceKind.Pixiv)
        {
            PixivDownloadStatesChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
