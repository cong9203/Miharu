using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Brief #20 extensibility seam for <see cref="DownloadSourceKind.MangaDex"/>.
/// Replaced directly in Brief #20 without touching the queue engine, SQLite schema, or post-processor.
/// </summary>
public sealed class MangaDexDownloadHandler : IDownloadSourceHandler
{
    public DownloadSourceKind SourceKind => DownloadSourceKind.MangaDex;

    public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.MangaDex;

    public Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
        DownloadJob job,
        string stagingDirectory,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("MangaDex downloads will be enabled in the next update.");
    }
}
