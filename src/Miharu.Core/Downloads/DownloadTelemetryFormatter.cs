using System.Globalization;
using Miharu.Core.Formatting;

namespace Miharu.Core.Downloads;

/// <summary>
/// Thread-safe sliding-window download speed tracker for smooth real-time byte-rate telemetry.
/// </summary>
public sealed class RollingSpeedTracker
{
    private readonly Lock _lock = new();
    private readonly Queue<(long TimestampMs, long DeltaBytes)> _samples = new();
    private readonly long _windowMs;
    private long _windowBytes;

    public RollingSpeedTracker(TimeSpan? window = null)
    {
        _windowMs = (long)Math.Max(500, (window ?? TimeSpan.FromSeconds(4)).TotalMilliseconds);
    }

    public double RecordBytes(long deltaBytes, long nowMs)
    {
        lock (_lock)
        {
            if (deltaBytes > 0)
            {
                _samples.Enqueue((nowMs, deltaBytes));
                _windowBytes += deltaBytes;
            }

            PruneLocked(nowMs);

            if (_samples.Count == 0 || _windowBytes <= 0)
            {
                return 0.0;
            }

            long oldestMs = _samples.Peek().TimestampMs;
            double elapsedSeconds = Math.Max(0.5, (nowMs - oldestMs) / 1000.0);
            return _windowBytes / elapsedSeconds;
        }
    }

    public double GetCurrentSpeed(long nowMs)
    {
        lock (_lock)
        {
            PruneLocked(nowMs);
            if (_samples.Count == 0 || _windowBytes <= 0)
            {
                return 0.0;
            }

            long oldestMs = _samples.Peek().TimestampMs;
            double elapsedSeconds = Math.Max(0.5, (nowMs - oldestMs) / 1000.0);
            return _windowBytes / elapsedSeconds;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _samples.Clear();
            _windowBytes = 0;
        }
    }

    private void PruneLocked(long nowMs)
    {
        long cutoff = nowMs - _windowMs;
        while (_samples.Count > 0 && _samples.Peek().TimestampMs < cutoff)
        {
            (_, long expiredBytes) = _samples.Dequeue();
            _windowBytes -= expiredBytes;
        }

        if (_windowBytes < 0)
        {
            _windowBytes = 0;
        }
    }
}

/// <summary>
/// Formats download card progress percentages and tabular telemetry strings
/// (<c>XX / XX (XX%) · size · speed</c>), automatically hiding the network speed segment
/// whenever a job is not actively <see cref="DownloadJobStatus.Downloading"/>.
/// </summary>
public static class DownloadTelemetryFormatter
{
    public static double CalculateProgressPercent(int completedPages, int totalPages, DownloadJobStatus status)
    {
        if (status == DownloadJobStatus.Completed)
        {
            return 100.0;
        }

        if (totalPages <= 0)
        {
            return 0.0;
        }

        double ratio = Math.Clamp((double)completedPages / totalPages, 0.0, 1.0);
        return Math.Round(ratio * 100.0, 1);
    }

    public static string FormatSpeed(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond <= 0)
        {
            return "0 KB/s";
        }

        if (bytesPerSecond < 1024.0 * 1024.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / 1024.0:0.0} KB/s");
        }

        double mbPerSecond = bytesPerSecond / (1024.0 * 1024.0);
        return string.Create(CultureInfo.InvariantCulture, $"{mbPerSecond:0.0} MB/s");
    }

    public static string FormatTelemetryLine(
        DownloadJobStatus status,
        int completedPages,
        int totalPages,
        long downloadedBytes,
        double bytesPerSecond)
    {
        int safeCompleted = Math.Max(0, completedPages);
        int safeTotal = Math.Max(0, totalPages);
        string sizeText = ByteSizeFormatter.Format(Math.Max(0, downloadedBytes));

        string pageSegment;
        if (safeTotal > 0)
        {
            int clampedCompleted = Math.Min(safeCompleted, safeTotal);
            int percent = status == DownloadJobStatus.Completed
                ? 100
                : (int)Math.Round(Math.Clamp((double)clampedCompleted / safeTotal, 0.0, 1.0) * 100.0);

            pageSegment = string.Create(
                CultureInfo.InvariantCulture,
                $"{clampedCompleted} / {safeTotal} ({percent}%)");
        }
        else if (safeCompleted > 0)
        {
            pageSegment = safeCompleted == 1
                ? "1 page"
                : string.Create(CultureInfo.InvariantCulture, $"{safeCompleted} pages");
        }
        else
        {
            pageSegment = status switch
            {
                DownloadJobStatus.Downloading => "Probing...",
                DownloadJobStatus.Packaging => "Packaging...",
                DownloadJobStatus.Completed => "Completed",
                _ => "0 / ?"
            };
        }

        if (status == DownloadJobStatus.Downloading)
        {
            return $"{pageSegment} · {sizeText} · {FormatSpeed(bytesPerSecond)}";
        }

        return $"{pageSegment} · {sizeText}";
    }
}
