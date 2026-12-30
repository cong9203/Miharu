using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Infrastructure.Downloads;

namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight desktop bridge connecting <see cref="DownloadQueueService"/> to <c>MangaDexDetailView</c>
/// for live chapter download status badges and single/batch chapter enqueuing.
/// </summary>
public sealed class MangaDexDownloadBridge : IDisposable
{
    private readonly DownloadQueueService _queueService;
    private Action? _navigateToDownloader;
    private bool _disposed;

    public MangaDexDownloadBridge(DownloadQueueService queueService)
    {
        ArgumentNullException.ThrowIfNull(queueService);
        _queueService = queueService;
        _queueService.JobsChanged += OnQueueJobsChanged;
        _queueService.JobUpdated += OnQueueJobUpdated;
    }

    public event EventHandler? MangaDexDownloadStatesChanged;

    public void AttachNavigateToDownloader(Action navigateToDownloader)
    {
        _navigateToDownloader = navigateToDownloader;
    }

    public DownloadJobStatus? GetChapterDownloadStatus(string chapterId) =>
        _queueService.GetMangaDexChapterStatus(chapterId);

    /// <summary>
    /// Enqueues a single readable MangaDex chapter into <see cref="DownloadQueueService"/>.
    /// Returns <see langword="true"/> when newly enqueued, or <see langword="false"/> if already active.
    /// </summary>
    public async Task<bool> EnqueueChapterAsync(
        MangaDexManga manga,
        MangaDexChapter chapter,
        bool navigateIfAlreadyActive = true,
        string? chapterLabelDisambiguator = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manga);
        ArgumentNullException.ThrowIfNull(chapter);

        if (chapter.IsExternalOnly || string.IsNullOrWhiteSpace(chapter.Id))
        {
            return false;
        }

        string canonicalUrl = $"https://mangadex.org/chapter/{chapter.Id}";
        if (_queueService.FindActiveJobByUrl(canonicalUrl) is not null)
        {
            if (navigateIfAlreadyActive)
            {
                _navigateToDownloader?.Invoke();
            }

            return false;
        }

        string chapterLabel = string.IsNullOrWhiteSpace(chapterLabelDisambiguator)
            ? chapter.ShortChapterLabel
            : $"{chapter.ShortChapterLabel} ({chapterLabelDisambiguator})";

        string jobTitle = $"{manga.Title} — {chapterLabel}";
        IReadOnlyList<string>? tags = manga.Tags is { Count: > 0 }
            ? manga.Tags.Select(static t => t.Name).Where(static n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : null;

        var classified = new ClassifiedDownloadUrl(
            SourceKind: DownloadSourceKind.MangaDex,
            CanonicalUrl: canonicalUrl,
            SiteName: "MangaDex",
            ExternalItemId: chapter.Id,
            InitialTitle: jobTitle);

        (_, bool wasAlreadyActive) = await _queueService.EnqueueAsync(
            classified: classified,
            titleOverride: jobTitle,
            artistOverride: manga.PrimaryCreator,
            totalPagesOverride: chapter.PageCount > 0 ? chapter.PageCount : null,
            tagsOverride: tags,
            chapterLabelOverride: chapterLabel,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return !wasAlreadyActive;
    }

    /// <summary>
    /// Enqueues a batch of readable MangaDex chapters, disambiguating duplicate chapter labels
    /// from different scanlation groups cleanly so post-processing never clobbers files.
    /// </summary>
    public async Task<(int AddedCount, int SkippedDuplicateCount)> EnqueueChaptersBatchAsync(
        MangaDexManga manga,
        IReadOnlyList<MangaDexChapter> chapters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manga);
        ArgumentNullException.ThrowIfNull(chapters);

        // Count occurrences of each ShortChapterLabel so duplicate chapter numbers from
        // different scanlation groups receive a clean group/language disambiguator.
        var labelCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (MangaDexChapter ch in chapters)
        {
            if (ch.IsExternalOnly)
            {
                continue;
            }

            labelCounts.TryGetValue(ch.ShortChapterLabel, out int count);
            labelCounts[ch.ShortChapterLabel] = count + 1;
        }

        int added = 0;
        int duplicates = 0;

        foreach (MangaDexChapter ch in chapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ch.IsExternalOnly)
            {
                continue;
            }

            string? disambiguator = null;
            if (labelCounts.TryGetValue(ch.ShortChapterLabel, out int count) && count > 1)
            {
                disambiguator = !string.IsNullOrWhiteSpace(ch.ScanlationGroup)
                    ? ch.ScanlationGroup.Trim()
                    : MangaDexLanguage.GetCompactCode(ch.TranslatedLanguage);
            }

            bool wasAdded = await EnqueueChapterAsync(
                manga: manga,
                chapter: ch,
                navigateIfAlreadyActive: false,
                chapterLabelDisambiguator: disambiguator,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (wasAdded)
            {
                added++;
            }
            else
            {
                duplicates++;
            }
        }

        return (added, duplicates);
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
        MangaDexDownloadStatesChanged?.Invoke(this, EventArgs.Empty);

    private void OnQueueJobUpdated(object? sender, DownloadJobUpdateEventArgs e)
    {
        if (e.Job.SourceKind == DownloadSourceKind.MangaDex)
        {
            MangaDexDownloadStatesChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
