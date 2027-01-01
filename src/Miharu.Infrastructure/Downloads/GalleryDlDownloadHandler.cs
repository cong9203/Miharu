using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Miharu.Core.Downloads;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Exception thrown when a <c>hitomi.la</c> or generic <c>gallery-dl</c> download is started
/// before <c>gallery-dl.exe</c> has been installed via <c>Settings -&gt; Downloader</c>.
/// </summary>
public sealed class GalleryDlNotInstalledException : InvalidOperationException
{
    public GalleryDlNotInstalledException()
        : base("gallery-dl.exe is not installed. Download it in Settings -> Downloader first.")
    {
    }
}

/// <summary>
/// <c>gallery-dl.exe</c> sidecar download handler supporting <c>hitomi.la</c> and generic sites with:
/// UTF-8 Windows console enforcement (<c>PYTHONUTF8=1</c>, <c>PYTHONIOENCODING=utf-8</c>),
/// lightweight <c>-j</c> metadata/page-count probing with graceful indeterminate fallback,
/// resumable staging (<c>--download-archive</c> + ordered manifest), clean process-tree termination
/// on Pause/Cancel, and smooth rolling byte/speed telemetry.
/// </summary>
public sealed class GalleryDlDownloadHandler : IDownloadSourceHandler
{
    private const int MaxProbeStdoutBytes = 10 * 1024 * 1024;
    private const int MaxCapturedStderrLines = 15;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan TelemetryPollInterval = TimeSpan.FromMilliseconds(500);

    private readonly IGalleryDlToolManager _toolManager;
    private readonly DownloadThumbnailHelper _thumbnailHelper;

    public GalleryDlDownloadHandler(
        IGalleryDlToolManager toolManager,
        DownloadThumbnailHelper thumbnailHelper)
    {
        ArgumentNullException.ThrowIfNull(toolManager);
        ArgumentNullException.ThrowIfNull(thumbnailHelper);

        _toolManager = toolManager;
        _thumbnailHelper = thumbnailHelper;
    }

    public DownloadSourceKind SourceKind => DownloadSourceKind.GalleryDl;

    public bool CanHandle(DownloadSourceKind sourceKind) =>
        sourceKind is DownloadSourceKind.Hitomi or DownloadSourceKind.GalleryDl;

    public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
        DownloadJob job,
        string stagingDirectory,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentNullException.ThrowIfNull(callbacks);

        if (!_toolManager.IsInstalled)
        {
            throw new GalleryDlNotInstalledException();
        }

        string filesDir = Path.Combine(stagingDirectory, "files");
        string archivePath = Path.Combine(stagingDirectory, "archive.txt");
        string manifestPath = Path.Combine(stagingDirectory, "manifest.txt");

        Directory.CreateDirectory(filesDir);

        string resolvedTitle = job.Title;
        string? resolvedArtist = job.Artist;
        IReadOnlyList<string> resolvedTags = job.Tags;
        int resolvedTotalPages = job.TotalPages;
        string? resolvedItemId = job.ExternalItemId;
        string? resolvedChapter = job.ChapterLabel;
        string? resolvedSite = job.SiteName;
        string? resolvedSummary = job.Summary;

        // Lightweight metadata & page-count pre-probe (skipped on resume if already probed cleanly).
        bool needsProbe = resolvedTotalPages <= 0 || IsPlaceholderTitle(resolvedTitle);
        if (needsProbe)
        {
            ProbeMetadata? probed = await TryProbeMetadataAsync(job.SourceUrl, cancellationToken).ConfigureAwait(false);
            if (probed is not null)
            {
                if (!string.IsNullOrWhiteSpace(probed.Title))
                {
                    resolvedTitle = probed.Title;
                }

                if (!string.IsNullOrWhiteSpace(probed.Artist))
                {
                    resolvedArtist = probed.Artist;
                }

                if (probed.Tags.Count > 0)
                {
                    resolvedTags = probed.Tags;
                }

                if (probed.TotalPages is > 0)
                {
                    resolvedTotalPages = probed.TotalPages.Value;
                }

                if (!string.IsNullOrWhiteSpace(probed.ExternalItemId))
                {
                    resolvedItemId = probed.ExternalItemId;
                }

                if (!string.IsNullOrWhiteSpace(probed.ChapterLabel))
                {
                    resolvedChapter = probed.ChapterLabel;
                }

                if (!string.IsNullOrWhiteSpace(probed.SiteName))
                {
                    resolvedSite = probed.SiteName;
                }

                if (!string.IsNullOrWhiteSpace(probed.Summary))
                {
                    resolvedSummary = probed.Summary;
                }

                callbacks.OnMetadataResolved(new DownloadMetadataUpdate(
                    Title: resolvedTitle,
                    Artist: resolvedArtist,
                    Tags: resolvedTags,
                    TotalPages: resolvedTotalPages > 0 ? resolvedTotalPages : null,
                    ExternalItemId: resolvedItemId,
                    ChapterLabel: resolvedChapter,
                    SiteName: resolvedSite,
                    Summary: resolvedSummary));
            }
        }

        // Load already-downloaded files from previous run (Pause -> Resume / App Restart).
        var orderedRelativeFiles = new List<string>();
        var knownRelativeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        LoadExistingManifest(manifestPath, filesDir, orderedRelativeFiles, knownRelativeFiles);

        // Also discover any completed image files in filesDir that weren't flushed to manifest yet.
        foreach (string existingFile in Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!SupportedMediaFormats.IsSupportedDownloadImageFile(existingFile) || existingFile.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (new FileInfo(existingFile).Length <= 0)
            {
                continue;
            }

            string rel = Path.GetRelativePath(filesDir, existingFile);
            if (knownRelativeFiles.Add(rel))
            {
                orderedRelativeFiles.Add(rel);
                AppendManifestLine(manifestPath, rel);
            }
        }

        int completedPages = orderedRelativeFiles.Count;
        long baselineBytes = CalculateDirectoryBytes(filesDir);
        long lastObservedBytes = baselineBytes;
        var speedTracker = new RollingSpeedTracker();
        var stopwatch = Stopwatch.StartNew();
        int thumbnailGenerated = !string.IsNullOrWhiteSpace(job.ThumbnailPath) && File.Exists(job.ThumbnailPath) ? 1 : 0;

        if (thumbnailGenerated == 0 && orderedRelativeFiles.Count > 0)
        {
            string firstExisting = Path.Combine(filesDir, orderedRelativeFiles[0]);
            await TryEmitThumbnailAsync(job.Id, firstExisting, callbacks, cancellationToken).ConfigureAwait(false);
            if (File.Exists(_thumbnailHelper.GetExpectedThumbnailPath(job.Id)))
            {
                Interlocked.Exchange(ref thumbnailGenerated, 1);
            }
        }

        callbacks.OnProgress(new DownloadProgressUpdate(
            CompletedPages: completedPages,
            TotalPages: resolvedTotalPages,
            DownloadedBytes: baselineBytes,
            BytesPerSecond: 0));

        ProcessStartInfo startInfo = CreateGalleryDlStartInfo(_toolManager.ExecutablePath);
        startInfo.ArgumentList.Add("-D");
        startInfo.ArgumentList.Add(filesDir);
        startInfo.ArgumentList.Add("--download-archive");
        startInfo.ArgumentList.Add(archivePath);
        startInfo.ArgumentList.Add("--no-mtime");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add(job.SourceUrl);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to launch gallery-dl.exe process.");

        var stderrLines = new Queue<string>(MaxCapturedStderrLines + 1);
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task? thumbnailTask = null;

        using CancellationTokenRegistration cancelRegistration = cancellationToken.Register(() => TryKillProcessTree(process));

        // Background byte-delta & rolling speed watcher (captures mid-file .part byte progress too).
        Task telemetryTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TelemetryPollInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(pollCts.Token).ConfigureAwait(false))
                {
                    long currentBytes = CalculateDirectoryBytes(filesDir);
                    long prevBytes = Interlocked.Exchange(ref lastObservedBytes, currentBytes);
                    long delta = Math.Max(0L, currentBytes - prevBytes);
                    long nowMs = stopwatch.ElapsedMilliseconds;
                    double speed = delta > 0
                        ? speedTracker.RecordBytes(delta, nowMs)
                        : speedTracker.GetCurrentSpeed(nowMs);

                    int currentPages = Volatile.Read(ref completedPages);
                    int effectiveTotal = resolvedTotalPages > 0 ? Math.Max(resolvedTotalPages, currentPages) : 0;

                    callbacks.OnProgress(new DownloadProgressUpdate(
                        CompletedPages: currentPages,
                        TotalPages: effectiveTotal,
                        DownloadedBytes: currentBytes,
                        BytesPerSecond: speed));
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown when process exits or job pauses.
            }
        }, CancellationToken.None);

        Task stderrTask = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } errLine)
                {
                    if (string.IsNullOrWhiteSpace(errLine))
                    {
                        continue;
                    }

                    lock (stderrLines)
                    {
                        if (stderrLines.Count >= MaxCapturedStderrLines)
                        {
                            stderrLines.Dequeue();
                        }

                        stderrLines.Enqueue(errLine.Trim());
                    }
                }
            }
            catch
            {
                // Ignore stream close on process termination.
            }
        }, CancellationToken.None);

        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } rawLine)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? filePath = TryResolveDownloadedFileFromStdout(rawLine, filesDir);
                if (filePath is null || !File.Exists(filePath) || !SupportedMediaFormats.IsSupportedDownloadImageFile(filePath))
                {
                    continue;
                }

                string relativePath = Path.GetRelativePath(filesDir, filePath);
                bool added;
                lock (orderedRelativeFiles)
                {
                    added = knownRelativeFiles.Add(relativePath);
                    if (added)
                    {
                        orderedRelativeFiles.Add(relativePath);
                        AppendManifestLine(manifestPath, relativePath);
                    }
                }

                if (added)
                {
                    int newCount = Interlocked.Increment(ref completedPages);
                    long currentBytes = CalculateDirectoryBytes(filesDir);
                    long prevBytes = Interlocked.Exchange(ref lastObservedBytes, currentBytes);
                    long delta = Math.Max(0L, currentBytes - prevBytes);
                    long nowMs = stopwatch.ElapsedMilliseconds;
                    double speed = delta > 0
                        ? speedTracker.RecordBytes(delta, nowMs)
                        : speedTracker.GetCurrentSpeed(nowMs);

                    int effectiveTotal = resolvedTotalPages > 0 ? Math.Max(resolvedTotalPages, newCount) : 0;
                    callbacks.OnProgress(new DownloadProgressUpdate(
                        CompletedPages: newCount,
                        TotalPages: effectiveTotal,
                        DownloadedBytes: currentBytes,
                        BytesPerSecond: speed));

                    if (Interlocked.CompareExchange(ref thumbnailGenerated, 1, 0) == 0)
                    {
                        thumbnailTask = TryEmitThumbnailAsync(job.Id, filePath, callbacks, cancellationToken);
                    }
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            try
            {
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort wait.
            }

            throw;
        }
        finally
        {
            pollCts.Cancel();
            try
            {
                await Task.WhenAll(telemetryTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore background task cleanup timeouts.
            }

            if (thumbnailTask is not null)
            {
                try
                {
                    await thumbnailTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort wait so staging cleanup never races with thumbnail decoding.
                }
            }
        }

        if (process.ExitCode != 0)
        {
            string detail;
            lock (stderrLines)
            {
                detail = stderrLines.Count > 0
                    ? stderrLines.Last()
                    : $"gallery-dl.exe exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.";
            }

            throw new InvalidOperationException(detail);
        }

        // Catch any final downloaded images in filesDir not echoed on stdout.
        foreach (string diskFile in Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!SupportedMediaFormats.IsSupportedDownloadImageFile(diskFile) ||
                diskFile.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
                new FileInfo(diskFile).Length <= 0)
            {
                continue;
            }

            string rel = Path.GetRelativePath(filesDir, diskFile);
            lock (orderedRelativeFiles)
            {
                if (knownRelativeFiles.Add(rel))
                {
                    orderedRelativeFiles.Add(rel);
                    AppendManifestLine(manifestPath, rel);
                }
            }
        }

        var stagedFiles = new List<DownloadStagedFile>(orderedRelativeFiles.Count);
        foreach (string relative in orderedRelativeFiles)
        {
            string fullPath = Path.Combine(filesDir, relative);
            if (File.Exists(fullPath) && new FileInfo(fullPath).Length > 0)
            {
                stagedFiles.Add(new DownloadStagedFile(fullPath, Path.GetFileName(fullPath)));
            }
        }

        if (stagedFiles.Count > 0 && Volatile.Read(ref thumbnailGenerated) == 0)
        {
            await TryEmitThumbnailAsync(job.Id, stagedFiles[0].StagedFilePath, callbacks, cancellationToken).ConfigureAwait(false);
        }

        long finalBytes = CalculateDirectoryBytes(filesDir);
        int finalTotal = Math.Max(resolvedTotalPages, stagedFiles.Count);
        callbacks.OnProgress(new DownloadProgressUpdate(
            CompletedPages: stagedFiles.Count,
            TotalPages: finalTotal,
            DownloadedBytes: finalBytes,
            BytesPerSecond: 0));

        return new DownloadSourceExecutionResult(
            StagedFiles: stagedFiles,
            Title: resolvedTitle,
            Artist: resolvedArtist,
            Tags: resolvedTags,
            ExternalItemId: resolvedItemId,
            ChapterLabel: resolvedChapter,
            SiteName: resolvedSite,
            Summary: resolvedSummary);
    }

    /// <summary>
    /// Parses <c>gallery-dl -j &lt;url&gt;</c> JSON output into structured gallery metadata without reflection.
    /// </summary>
    public static ProbeMetadata? ParseProbeJson(string jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            JsonElement? dirMeta = null;
            JsonElement? firstFileMeta = null;
            int fileEntryCount = 0;

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() < 2)
                {
                    continue;
                }

                if (item[0].ValueKind != JsonValueKind.Number || !item[0].TryGetInt32(out int messageType))
                {
                    continue;
                }

                if (messageType == 2 && item[1].ValueKind == JsonValueKind.Object && dirMeta is null)
                {
                    dirMeta = item[1].Clone();
                }
                else if (messageType == 3)
                {
                    fileEntryCount++;
                    if (firstFileMeta is null && item.GetArrayLength() >= 3 && item[2].ValueKind == JsonValueKind.Object)
                    {
                        firstFileMeta = item[2].Clone();
                    }
                }
            }

            JsonElement? primary = dirMeta ?? firstFileMeta;
            if (primary is null)
            {
                return fileEntryCount > 0
                    ? new ProbeMetadata(null, null, [], fileEntryCount, null, null, null, null)
                    : null;
            }

            JsonElement meta = primary.Value;
            string? title = ReadFirstString(meta, "title", "gallery_title", "manga", "name", "filename");
            string? artist = ReadArtist(meta);
            IReadOnlyList<string> tags = ReadTags(meta);
            int? declaredCount = ReadPositiveInt(meta, "count", "num_pages", "pages");
            int? totalPages = declaredCount ?? (fileEntryCount > 0 ? fileEntryCount : null);
            string? itemId = ReadFirstStringOrNumber(meta, "gallery_id", "id", "post_id", "chapter_id");
            string? chapter = ReadFirstStringOrNumber(meta, "chapter_string", "chapter", "chapter_title");
            string? site = ReadFirstString(meta, "category", "subcategory");
            string? summary = ReadFirstString(meta, "description", "summary");

            return new ProbeMetadata(
                Title: title,
                Artist: artist,
                Tags: tags,
                TotalPages: totalPages,
                ExternalItemId: itemId,
                ChapterLabel: chapter,
                SiteName: site,
                Summary: summary);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<ProbeMetadata?> TryProbeMetadataAsync(string url, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ProbeTimeout);

        ProcessStartInfo startInfo = CreateGalleryDlStartInfo(_toolManager.ExecutablePath);
        startInfo.ArgumentList.Add("-j");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add(url);

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return null;
        }

        using CancellationTokenRegistration cancelReg = timeoutCts.Token.Register(() => TryKillProcessTree(process));

        Task stderrDrainTask = DrainStreamAsync(process.StandardError, timeoutCts.Token);

        try
        {
            var sb = new StringBuilder(4096);
            char[] buffer = new char[8192];
            int totalChars = 0;

            while (true)
            {
                int read = await process.StandardOutput.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                totalChars += read;
                if (totalChars > MaxProbeStdoutBytes)
                {
                    TryKillProcessTree(process);
                    return null;
                }

                sb.Append(buffer, 0, read);
            }

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? ParseProbeJson(sb.ToString()) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKillProcessTree(process);
            throw;
        }
        catch
        {
            TryKillProcessTree(process);
            return null;
        }
        finally
        {
            try
            {
                await stderrDrainTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore stderr drain shutdown errors.
            }
        }
    }

    private static async Task DrainStreamAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        char[] scratch = new char[2048];
        try
        {
            while (await reader.ReadAsync(scratch, cancellationToken).ConfigureAwait(false) > 0)
            {
            }
        }
        catch
        {
            // Ignore stream close/cancel on process shutdown.
        }
    }

    private async Task TryEmitThumbnailAsync(
        Guid jobId,
        string imagePath,
        DownloadExecutionCallbacks callbacks,
        CancellationToken cancellationToken)
    {
        try
        {
            string? thumbPath = await _thumbnailHelper
                .TryGenerateThumbnailAsync(jobId, imagePath, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(thumbPath))
            {
                callbacks.OnThumbnailAvailable(thumbPath);
            }
        }
        catch
        {
            // Ignore thumbnail generation error so download never fails because of preview decoding.
        }
    }

    private static ProcessStartInfo CreateGalleryDlStartInfo(string executablePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // Force UTF-8 on Windows so Japanese/Unicode metadata and file paths never garble on local code pages.
        startInfo.Environment["PYTHONUTF8"] = "1";
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        return startInfo;
    }

    private static string? TryResolveDownloadedFileFromStdout(string? line, string filesDir)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        string candidate = line.Trim();
        if (candidate.StartsWith("# ", StringComparison.Ordinal))
        {
            candidate = candidate[2..].Trim();
        }
        else if (candidate.StartsWith('#'))
        {
            candidate = candidate[1..].Trim();
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        try
        {
            string resolved = Path.IsPathRooted(candidate)
                ? Path.GetFullPath(candidate)
                : Path.GetFullPath(Path.Combine(filesDir, candidate));

            if (!DownloadPathTemplateResolver.IsPathInsideRoot(resolved, filesDir))
            {
                return null;
            }

            return File.Exists(resolved) ? resolved : null;
        }
        catch
        {
            return null;
        }
    }

    private static void LoadExistingManifest(
        string manifestPath,
        string filesDir,
        List<string> orderedRelativeFiles,
        HashSet<string> knownRelativeFiles)
    {
        if (!File.Exists(manifestPath))
        {
            return;
        }

        try
        {
            foreach (string raw in File.ReadLines(manifestPath, Encoding.UTF8))
            {
                string rel = raw.Trim();
                if (string.IsNullOrWhiteSpace(rel))
                {
                    continue;
                }

                string full = Path.GetFullPath(Path.Combine(filesDir, rel));
                if (!DownloadPathTemplateResolver.IsPathInsideRoot(full, filesDir))
                {
                    continue;
                }

                if (File.Exists(full) && new FileInfo(full).Length > 0 && knownRelativeFiles.Add(rel))
                {
                    orderedRelativeFiles.Add(rel);
                }
            }
        }
        catch
        {
            // Ignore unreadable manifest; disk enumeration will still recover files.
        }
    }

    private static void AppendManifestLine(string manifestPath, string relativePath)
    {
        try
        {
            File.AppendAllText(manifestPath, relativePath + Environment.NewLine, new UTF8Encoding(false));
        }
        catch
        {
            // Best-effort manifest persistence.
        }
    }

    private static long CalculateDirectoryBytes(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            return 0;
        }

        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // File might be renamed/moved mid-enumeration.
                }
            }
        }
        catch
        {
            // Ignore transient directory enumeration errors.
        }

        return total;
    }

    private static bool IsPlaceholderTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) ||
        title.StartsWith("Hitomi Gallery #", StringComparison.OrdinalIgnoreCase) ||
        title.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        title.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        title.Contains(" — ", StringComparison.Ordinal);

    private static void TryKillProcessTree(Process process)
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
            // Process may have already exited.
        }
    }

    private static string? ReadFirstString(JsonElement obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (!obj.TryGetProperty(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.String)
            {
                string? val = el.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
        }

        return null;
    }

    private static string? ReadFirstStringOrNumber(JsonElement obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (!obj.TryGetProperty(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.String)
            {
                string? val = el.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
            else if (el.ValueKind == JsonValueKind.Number)
            {
                string raw = el.GetRawText().Trim();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    return raw;
                }
            }
        }

        return null;
    }

    private static int? ReadPositiveInt(JsonElement obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (!obj.TryGetProperty(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int num) && num > 0)
            {
                return num;
            }

            if (el.ValueKind == JsonValueKind.String &&
                int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
                parsed > 0)
            {
                return parsed;
            }
        }

        return null;
    }

    private static string? ReadArtist(JsonElement obj)
    {
        string[] keys = ["artist", "artists", "author", "uploader", "user", "group", "groups"];
        foreach (string key in keys)
        {
            if (!obj.TryGetProperty(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.String)
            {
                string? val = el.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                var names = new List<string>();
                foreach (JsonElement item in el.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? name = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            names.Add(name);
                        }
                    }
                    else if (item.ValueKind == JsonValueKind.Object &&
                             item.TryGetProperty("name", out JsonElement nameEl) &&
                             nameEl.ValueKind == JsonValueKind.String)
                    {
                        string? name = nameEl.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            names.Add(name);
                        }
                    }
                }

                if (names.Count > 0)
                {
                    return string.Join(", ", names.Distinct(StringComparer.OrdinalIgnoreCase));
                }
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                string? nested = ReadFirstString(el, "name", "username", "account");
                if (!string.IsNullOrWhiteSpace(nested))
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ReadTags(JsonElement obj)
    {
        var tags = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] keys = ["tags", "parody", "characters"];

        foreach (string key in keys)
        {
            if (!obj.TryGetProperty(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in el.EnumerateArray())
                {
                    string? tag = item.ValueKind == JsonValueKind.String
                        ? item.GetString()?.Trim()
                        : (item.ValueKind == JsonValueKind.Object ? ReadFirstString(item, "name", "tag") : null);

                    if (!string.IsNullOrWhiteSpace(tag) && seen.Add(tag))
                    {
                        tags.Add(tag);
                    }
                }
            }
            else if (el.ValueKind == JsonValueKind.String)
            {
                string? raw = el.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    foreach (string part in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (seen.Add(part))
                        {
                            tags.Add(part);
                        }
                    }
                }
            }
        }

        return tags;
    }

    public sealed record ProbeMetadata(
        string? Title,
        string? Artist,
        IReadOnlyList<string> Tags,
        int? TotalPages,
        string? ExternalItemId,
        string? ChapterLabel,
        string? SiteName,
        string? Summary);
}
