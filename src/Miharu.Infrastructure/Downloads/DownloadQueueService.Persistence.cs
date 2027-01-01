using Miharu.Core.Downloads;

namespace Miharu.Infrastructure.Downloads;

public sealed partial class DownloadQueueService
{
    private async Task PersistJobOrderedAsync(DownloadJob job)
    {
        await _persistGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _repository.UpdateJobAsync(job, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _persistGate.Release();
        }
    }

    private async Task PersistJobBestEffortAsync(Guid jobId, DownloadJobStatus expectedStatus)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await _persistGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            DownloadJob? snapshot = null;
            lock (_stateLock)
            {
                if (!_cancelRequested.Contains(jobId) &&
                    _jobs.TryGetValue(jobId, out DownloadJob? latest) &&
                    latest.Status == expectedStatus)
                {
                    snapshot = latest;
                }
            }

            if (snapshot is not null)
            {
                await _repository.UpdateJobAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore transient DB write failures during mid-download progress ticks.
        }
        finally
        {
            try
            {
                _persistGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Shutdown race; ignore.
            }
        }
    }
}
