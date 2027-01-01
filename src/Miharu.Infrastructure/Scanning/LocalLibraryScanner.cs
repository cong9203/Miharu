using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Infrastructure.Archives;
using Miharu.Infrastructure.Metadata;

namespace Miharu.Infrastructure.Scanning;

/// <summary>
/// Incrementally scans a local library root supporting both 3-tier (<c>Root &gt; Series &gt; Volume &gt; Chapter</c>)
/// and 2-tier (<c>Root &gt; Series &gt; Chapter</c>) hierarchies with mixed <c>CBZ</c>/<c>ZIP</c> archives and image folders.
/// Preserves existing <see cref="ReadingProgress"/> and user flags across re-scans.
/// </summary>
public sealed partial class LocalLibraryScanner : ILibraryScanner
{
    public const int MaxOperationsPerBatch = 200;
    private const string ComicInfoFileName = "ComicInfo.xml";

    private readonly ILibraryRepository _repository;
    private readonly LocalArchiveReader _archiveReader;
    private readonly IMetadataParser _metadataParser;

    public LocalLibraryScanner(
        ILibraryRepository repository,
        LocalArchiveReader? archiveReader = null,
        IMetadataParser? metadataParser = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        _repository = repository;
        _archiveReader = archiveReader ?? new LocalArchiveReader();
        _metadataParser = metadataParser ?? new ComicInfoXmlParser();
    }

    /// <inheritdoc />
    public async Task<ScanResult> ScanAsync(LibraryRoot root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedRootPath = Path.GetFullPath(root.Path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!Directory.Exists(normalizedRootPath))
        {
            throw new DirectoryNotFoundException($"Library root directory '{normalizedRootPath}' does not exist.");
        }

        var stopwatch = Stopwatch.StartNew();
        var now = DateTimeOffset.UtcNow;
        var warnings = new List<string>();

        var seriesAdded = 0;
        var seriesUpdated = 0;
        var seriesRemoved = 0;
        var chaptersAdded = 0;
        var chaptersUpdated = 0;
        var chaptersRemoved = 0;
        var chaptersUnchanged = 0;

        var existingSeriesList = await _repository.GetSeriesByRootAsync(root.Id, cancellationToken).ConfigureAwait(false);
        var existingSeriesMap = existingSeriesList.ToDictionary(
            static s => s.ExternalId,
            StringComparer.Ordinal);
        var existingChaptersBySeries = await _repository.GetChaptersByRootAsync(root.Id, cancellationToken).ConfigureAwait(false);

        var seenSeriesExternalIds = new HashSet<string>(StringComparer.Ordinal);

        var pendingSeriesToUpsert = new List<Series>();
        var pendingChaptersToUpsert = new List<Chapter>();
        var pendingChapterIdsToDelete = new List<Guid>();
        var pendingSeriesAdded = 0;
        var pendingSeriesUpdated = 0;
        var pendingChaptersAdded = 0;
        var pendingChaptersUpdated = 0;
        var pendingChaptersRemoved = 0;

        async Task FlushPendingBatchAsync(IReadOnlyList<Guid>? seriesIdsToDelete = null)
        {
            var batch = new LibraryScanBatch(
                pendingSeriesToUpsert,
                pendingChaptersToUpsert,
                pendingChapterIdsToDelete,
                seriesIdsToDelete ?? []);

            if (batch.IsEmpty)
            {
                return;
            }

            await _repository.ApplyScanBatchAsync(batch, cancellationToken).ConfigureAwait(false);

            seriesAdded += pendingSeriesAdded;
            seriesUpdated += pendingSeriesUpdated;
            chaptersAdded += pendingChaptersAdded;
            chaptersUpdated += pendingChaptersUpdated;
            chaptersRemoved += pendingChaptersRemoved;
            seriesRemoved += seriesIdsToDelete?.Count ?? 0;

            pendingSeriesToUpsert.Clear();
            pendingChaptersToUpsert.Clear();
            pendingChapterIdsToDelete.Clear();
            pendingSeriesAdded = 0;
            pendingSeriesUpdated = 0;
            pendingChaptersAdded = 0;
            pendingChaptersUpdated = 0;
            pendingChaptersRemoved = 0;
        }

        var seriesDirectories = DiscoverSeriesDirectories(normalizedRootPath);

        foreach (var seriesDir in seriesDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var seriesDirInfo = new DirectoryInfo(seriesDir);
            var seriesExternalId = NormalizeRelativeExternalId(normalizedRootPath, seriesDirInfo.FullName);

            var candidates = DiscoverChapterCandidates(seriesDirInfo);
            if (candidates.Count == 0)
            {
                continue;
            }

            existingSeriesMap.TryGetValue(seriesExternalId, out var existingSeries);

            var existingChaptersMap = existingSeries is not null &&
                                      existingChaptersBySeries.TryGetValue(existingSeries.Id, out var existingChapters)
                ? existingChapters.ToDictionary(static c => c.ExternalId, StringComparer.Ordinal)
                : new Dictionary<string, Chapter>(StringComparer.Ordinal);

            var seriesLevelMetadata = TryReadDirectoryComicInfo(seriesDirInfo.FullName, warnings);

            // Inspect new/modified chapters first so we only persist the series if it has at least one valid/retained chapter.
            var resolvedChapters = new List<ResolvedChapter>(candidates.Count);
            var seenChapterExternalIds = new HashSet<string>(StringComparer.Ordinal);
            ComicInfoMetadata? fallbackChapterMetadata = null;

            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                existingChaptersMap.TryGetValue(candidate.ExternalId, out var existingChapter);

                if (existingChapter is not null && IsChapterUnchanged(existingChapter, candidate))
                {
                    seenChapterExternalIds.Add(candidate.ExternalId);
                    chaptersUnchanged++;
                    resolvedChapters.Add(new ResolvedChapter(existingChapter, IsNew: false, IsUpdated: false, IsUnchanged: true));
                    continue;
                }

                var inspected = InspectCandidate(candidate, warnings);
                if (inspected is null)
                {
                    // On read/security failure for an already-indexed chapter, retain the existing row instead of wiping progress.
                    if (existingChapter is not null)
                    {
                        seenChapterExternalIds.Add(candidate.ExternalId);
                        chaptersUnchanged++;
                        resolvedChapters.Add(new ResolvedChapter(existingChapter, IsNew: false, IsUpdated: false, IsUnchanged: true));
                    }

                    continue;
                }

                if (inspected.PageCount <= 0)
                {
                    warnings.Add($"Skipped '{candidate.SourcePath}' because it contains no supported images.");
                    continue;
                }

                fallbackChapterMetadata ??= inspected.Metadata;

                var metadata = inspected.Metadata;
                var displayName = candidate.StorageType is ChapterStorageType.Archive or ChapterStorageType.Pdf
                    ? Path.GetFileNameWithoutExtension(candidate.SourcePath)
                    : new DirectoryInfo(candidate.SourcePath).Name;

                var title = !string.IsNullOrWhiteSpace(metadata?.Title)
                    ? metadata.Title!
                    : displayName;

                var volumeNumber = ParseDouble(metadata?.Volume) ??
                                   candidate.VolumeNumber ??
                                   TryParseVolumeNumber(displayName);

                var chapterNumber = ParseDouble(metadata?.Number) ??
                                    TryParseChapterNumber(displayName);

                var sortKey = candidate.VolumeName is not null
                    ? $"{candidate.VolumeName}/{displayName}"
                    : displayName;

                var chapter = new Chapter(
                    Id: existingChapter?.Id ?? Guid.NewGuid(),
                    SeriesId: existingSeries?.Id ?? Guid.Empty,
                    SourceType: SourceType.Local,
                    ExternalId: candidate.ExternalId,
                    Title: title,
                    VolumeName: candidate.VolumeName,
                    VolumeNumber: volumeNumber,
                    ChapterNumber: chapterNumber,
                    SortKey: sortKey,
                    StorageType: candidate.StorageType,
                    SourcePath: candidate.SourcePath,
                    PageCount: inspected.PageCount,
                    FileSizeBytes: candidate.FileSizeBytes,
                    FileModifiedAtUtc: candidate.FileModifiedAtUtc,
                    Summary: metadata?.Summary,
                    Writer: metadata?.Writer,
                    Penciller: metadata?.Penciller,
                    Tags: metadata?.GetCombinedTags(),
                    CreatedAtUtc: existingChapter?.CreatedAtUtc ?? now,
                    UpdatedAtUtc: now);

                seenChapterExternalIds.Add(candidate.ExternalId);
                resolvedChapters.Add(new ResolvedChapter(
                    chapter,
                    IsNew: existingChapter is null,
                    IsUpdated: existingChapter is not null,
                    IsUnchanged: false));
            }

            if (resolvedChapters.Count == 0)
            {
                continue;
            }

            seenSeriesExternalIds.Add(seriesExternalId);

            Guid targetSeriesId;
            if (existingSeries is { IsMetadataUserEdited: true })
            {
                targetSeriesId = existingSeries.Id;
            }
            else
            {
                var effectiveSeriesMetadata = seriesLevelMetadata
                    ?? fallbackChapterMetadata
                    ?? TryReadFirstUnchangedArchiveComicInfo(resolvedChapters, warnings);

                var seriesTitle = !string.IsNullOrWhiteSpace(effectiveSeriesMetadata?.Series)
                    ? effectiveSeriesMetadata.Series!
                    : !string.IsNullOrWhiteSpace(seriesLevelMetadata?.Title)
                        ? seriesLevelMetadata.Title!
                        : existingSeries?.Title ?? seriesDirInfo.Name;

                var author = effectiveSeriesMetadata?.GetResolvedAuthor() ?? existingSeries?.Author;
                var seriesName = effectiveSeriesMetadata?.Series ?? existingSeries?.SeriesName;
                var tags = effectiveSeriesMetadata?.GetCombinedTags() ?? existingSeries?.Tags;
                var year = effectiveSeriesMetadata?.Year ?? existingSeries?.Year;
                var characters = effectiveSeriesMetadata?.Characters ?? existingSeries?.Characters;

                if (existingSeries is null)
                {
                    var newSeries = new Series(
                        Id: Guid.NewGuid(),
                        LibraryRootId: root.Id,
                        SourceType: SourceType.Local,
                        ExternalId: seriesExternalId,
                        Title: seriesTitle,
                        SortTitle: seriesTitle,
                        Author: author,
                        Tags: tags,
                        CoverPath: null,
                        DominantColorHex: null,
                        IsFavorite: false,
                        PreferredReadingMode: null,
                        PreferredReadingDirection: null,
                        CreatedAtUtc: now,
                        UpdatedAtUtc: now,
                        Year: year,
                        Characters: characters,
                        IsMetadataUserEdited: false,
                        SeriesName: seriesName);

                    targetSeriesId = newSeries.Id;
                    pendingSeriesToUpsert.Add(newSeries);
                    pendingSeriesAdded++;
                }
                else if (HasSeriesMetadataChanged(existingSeries, seriesTitle, author, seriesName, tags, year, characters))
                {
                    var updatedSeries = existingSeries with
                    {
                        Title = seriesTitle,
                        SortTitle = seriesTitle,
                        Author = author,
                        SeriesName = seriesName,
                        Tags = tags,
                        Year = year,
                        Characters = characters,
                        UpdatedAtUtc = now
                    };

                    targetSeriesId = updatedSeries.Id;
                    pendingSeriesToUpsert.Add(updatedSeries);
                    pendingSeriesUpdated++;
                }
                else
                {
                    targetSeriesId = existingSeries.Id;
                }
            }

            foreach (var resolved in resolvedChapters)
            {
                if (resolved.IsUnchanged)
                {
                    continue;
                }

                var toSave = resolved.Chapter with { SeriesId = targetSeriesId };
                pendingChaptersToUpsert.Add(toSave);
                if (resolved.IsNew)
                {
                    pendingChaptersAdded++;
                }
                else if (resolved.IsUpdated)
                {
                    pendingChaptersUpdated++;
                }
            }

            foreach (var existingChapter in existingChaptersMap.Values)
            {
                if (!seenChapterExternalIds.Contains(existingChapter.ExternalId))
                {
                    pendingChapterIdsToDelete.Add(existingChapter.Id);
                    pendingChaptersRemoved++;
                }
            }

            // Flush only at a series boundary so a series and its chapters commit atomically.
            int pendingOpCount = pendingSeriesToUpsert.Count + pendingChaptersToUpsert.Count + pendingChapterIdsToDelete.Count;
            if (pendingOpCount >= MaxOperationsPerBatch)
            {
                await FlushPendingBatchAsync().ConfigureAwait(false);
            }
        }

        var seriesIdsToDelete = new List<Guid>();
        foreach (var existingSeries in existingSeriesMap.Values)
        {
            if (!seenSeriesExternalIds.Contains(existingSeries.ExternalId))
            {
                seriesIdsToDelete.Add(existingSeries.Id);
            }
        }

        if (seriesIdsToDelete.Count <= MaxOperationsPerBatch)
        {
            await FlushPendingBatchAsync(seriesIdsToDelete).ConfigureAwait(false);
        }
        else
        {
            await FlushPendingBatchAsync().ConfigureAwait(false);
            for (int offset = 0; offset < seriesIdsToDelete.Count; offset += MaxOperationsPerBatch)
            {
                int count = Math.Min(MaxOperationsPerBatch, seriesIdsToDelete.Count - offset);
                await FlushPendingBatchAsync(seriesIdsToDelete.GetRange(offset, count)).ConfigureAwait(false);
            }
        }

        await _repository.UpdateLibraryRootLastScannedAsync(root.Id, now, cancellationToken).ConfigureAwait(false);
        stopwatch.Stop();

        return new ScanResult(
            LibraryRootId: root.Id,
            SeriesAdded: seriesAdded,
            SeriesUpdated: seriesUpdated,
            SeriesRemoved: seriesRemoved,
            ChaptersAdded: chaptersAdded,
            ChaptersUpdated: chaptersUpdated,
            ChaptersRemoved: chaptersRemoved,
            ChaptersUnchanged: chaptersUnchanged,
            Duration: stopwatch.Elapsed,
            Warnings: warnings);
    }

    /// <inheritdoc />
    public ComicInfoMetadata? ReadSeriesComicInfo(string seriesDirectoryPath)
    {
        if (string.IsNullOrWhiteSpace(seriesDirectoryPath) || !Directory.Exists(seriesDirectoryPath))
        {
            return null;
        }

        var warnings = new List<string>();
        var folderMetadata = TryReadDirectoryComicInfo(seriesDirectoryPath, warnings);
        if (folderMetadata is not null)
        {
            return folderMetadata;
        }

        var candidates = DiscoverChapterCandidates(new DirectoryInfo(seriesDirectoryPath));
        return TryReadFirstArchiveComicInfo(candidates, warnings);
    }

    /// <summary>
    /// Normalizes a local relative path using forward slashes (<c>/</c>) so <c>ExternalId</c> values
    /// remain consistent across re-scans on Windows and POSIX filesystems.
    /// </summary>
    public static string NormalizeRelativeExternalId(string baseDirectory, string fullPath)
    {
        var relative = Path.GetRelativePath(baseDirectory, fullPath)
            .Replace('\\', '/')
            .Trim('/');

        return string.IsNullOrEmpty(relative) ? "." : relative;
    }

    /// <summary>
    /// Discovers series directories under a library root, supporting both direct series folders
    /// (<c>Root/SeriesName</c>, including 3-tier <c>Root/SeriesName/Vol 1/Ch 1.cbz</c>) and
    /// nested category subfolders (<c>Root/CategoryFolder/SeriesName/...</c>).
    /// </summary>
    private static List<string> DiscoverSeriesDirectories(string normalizedRootPath)
    {
        var result = new List<string>();
        var topLevelDirs = Directory.EnumerateDirectories(normalizedRootPath, "*", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, NaturalStringComparer.OrdinalIgnoreCase);

        foreach (var topDir in topLevelDirs)
        {
            var topDirInfo = new DirectoryInfo(topDir);
            if (IsCategorySubFolder(topDirInfo))
            {
                foreach (var nestedSeriesDir in Directory.EnumerateDirectories(topDir, "*", SearchOption.TopDirectoryOnly)
                    .OrderBy(Path.GetFileName, NaturalStringComparer.OrdinalIgnoreCase))
                {
                    result.Add(nestedSeriesDir);
                }
            }
            else
            {
                result.Add(topDir);
            }
        }

        return result;
    }

    private static bool IsCategorySubFolder(DirectoryInfo dir)
    {
        // A folder with direct archives/PDFs, direct loose images, or a series-level ComicInfo.xml is itself a series.
        if (dir.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
            .Any(static f =>
                SupportedMediaFormats.IsSupportedChapterFile(f.FullName) ||
                SupportedMediaFormats.IsSupportedReaderImageFile(f.FullName) ||
                string.Equals(f.Name, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var childDirs = dir.EnumerateDirectories("*", SearchOption.TopDirectoryOnly).ToList();
        if (childDirs.Count == 0)
        {
            return false;
        }

        bool anyChildHasArchivesOrSubDirsWithContent = false;
        bool anyChildLooksLikeVolume = false;

        foreach (var child in childDirs)
        {
            if (TryParseVolumeNumber(child.Name).HasValue)
            {
                anyChildLooksLikeVolume = true;
            }

            bool childHasDirectArchives = child.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                .Any(static f => SupportedMediaFormats.IsSupportedChapterFile(f.FullName));

            bool childHasGrandchildContent = false;
            foreach (var grandChild in child.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
            {
                if (grandChild.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                    .Any(static f =>
                        SupportedMediaFormats.IsSupportedChapterFile(f.FullName) ||
                        SupportedMediaFormats.IsSupportedReaderImageFile(f.FullName)))
                {
                    childHasGrandchildContent = true;
                    break;
                }
            }

            if (childHasDirectArchives || childHasGrandchildContent)
            {
                anyChildHasArchivesOrSubDirsWithContent = true;
            }
        }

        // If any child looks like a volume folder ("Vol 1", "Volume 2", etc.),
        // this top-level folder is a 3-tier Series (Series/Vol 1/Ch 1), not a category subfolder.
        if (anyChildLooksLikeVolume)
        {
            return false;
        }

        // Otherwise, if children contain archives or chapter/volume subdirectories,
        // treat this top-level folder as a category subfolder containing nested series folders.
        return anyChildHasArchivesOrSubDirsWithContent;
    }

    private static List<ChapterCandidate> DiscoverChapterCandidates(DirectoryInfo seriesDir)
    {
        var candidates = new List<ChapterCandidate>();

        // 2-tier archives/PDFs directly under the series folder: Root > Series > Chapter.{cbz,zip,cbr,cb7,pdf}
        foreach (var archiveFile in seriesDir.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
            .Where(static f => SupportedMediaFormats.IsSupportedChapterFile(f.FullName))
            .OrderBy(static f => f.Name, NaturalStringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(new ChapterCandidate(
                ExternalId: NormalizeRelativeExternalId(seriesDir.FullName, archiveFile.FullName),
                SourcePath: archiveFile.FullName,
                StorageType: SupportedMediaFormats.IsSupportedPdfFile(archiveFile.FullName)
                    ? ChapterStorageType.Pdf
                    : ChapterStorageType.Archive,
                VolumeName: null,
                VolumeNumber: null,
                FileSizeBytes: archiveFile.Length,
                FileModifiedAtUtc: TruncateToRoundtripUtc(archiveFile.LastWriteTimeUtc)));
        }

        // Subdirectories can be either 2-tier image chapters OR 3-tier volume folders.
        foreach (var childDir in seriesDir.EnumerateDirectories("*", SearchOption.TopDirectoryOnly)
            .OrderBy(static d => d.Name, NaturalStringComparer.OrdinalIgnoreCase))
        {
            var directImageStats = ComputeDirectoryImageStats(childDir.FullName);
            if (directImageStats.PageCount > 0)
            {
                // 2-tier directory chapter: Root > Series > ChapterFolder/*.jpg
                candidates.Add(new ChapterCandidate(
                    ExternalId: NormalizeRelativeExternalId(seriesDir.FullName, childDir.FullName),
                    SourcePath: childDir.FullName,
                    StorageType: ChapterStorageType.Directory,
                    VolumeName: null,
                    VolumeNumber: null,
                    FileSizeBytes: directImageStats.TotalBytes,
                    FileModifiedAtUtc: directImageStats.LatestModifiedUtc,
                    DirectoryPageCount: directImageStats.PageCount));
                continue;
            }

            // 3-tier volume folder: Root > Series > Volume > (Archive | ChapterFolder)
            var volumeName = childDir.Name;
            var volumeNumber = TryParseVolumeNumber(volumeName);

            foreach (var archiveFile in childDir.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                .Where(static f => SupportedMediaFormats.IsSupportedChapterFile(f.FullName))
                .OrderBy(static f => f.Name, NaturalStringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(new ChapterCandidate(
                    ExternalId: NormalizeRelativeExternalId(seriesDir.FullName, archiveFile.FullName),
                    SourcePath: archiveFile.FullName,
                    StorageType: SupportedMediaFormats.IsSupportedPdfFile(archiveFile.FullName)
                        ? ChapterStorageType.Pdf
                        : ChapterStorageType.Archive,
                    VolumeName: volumeName,
                    VolumeNumber: volumeNumber,
                    FileSizeBytes: archiveFile.Length,
                    FileModifiedAtUtc: TruncateToRoundtripUtc(archiveFile.LastWriteTimeUtc)));
            }

            foreach (var chapterDir in childDir.EnumerateDirectories("*", SearchOption.TopDirectoryOnly)
                .OrderBy(static d => d.Name, NaturalStringComparer.OrdinalIgnoreCase))
            {
                var stats = ComputeDirectoryImageStats(chapterDir.FullName);
                if (stats.PageCount == 0)
                {
                    continue;
                }

                candidates.Add(new ChapterCandidate(
                    ExternalId: NormalizeRelativeExternalId(seriesDir.FullName, chapterDir.FullName),
                    SourcePath: chapterDir.FullName,
                    StorageType: ChapterStorageType.Directory,
                    VolumeName: volumeName,
                    VolumeNumber: volumeNumber,
                    FileSizeBytes: stats.TotalBytes,
                    FileModifiedAtUtc: stats.LatestModifiedUtc,
                    DirectoryPageCount: stats.PageCount));
            }
        }

        // Fallback for loose images placed directly inside the series folder.
        if (candidates.Count == 0)
        {
            var looseStats = ComputeDirectoryImageStats(seriesDir.FullName);
            if (looseStats.PageCount > 0)
            {
                candidates.Add(new ChapterCandidate(
                    ExternalId: ".",
                    SourcePath: seriesDir.FullName,
                    StorageType: ChapterStorageType.Directory,
                    VolumeName: null,
                    VolumeNumber: null,
                    FileSizeBytes: looseStats.TotalBytes,
                    FileModifiedAtUtc: looseStats.LatestModifiedUtc,
                    DirectoryPageCount: looseStats.PageCount));
            }
        }

        candidates.Sort(static (a, b) =>
            NaturalStringComparer.OrdinalIgnoreCase.Compare(a.ExternalId, b.ExternalId));

        return candidates;
    }

    private InspectedCandidate? InspectCandidate(ChapterCandidate candidate, List<string> warnings)
    {
        if (candidate.StorageType is ChapterStorageType.Archive or ChapterStorageType.Pdf)
        {
            try
            {
                var inspection = _archiveReader.Inspect(candidate.SourcePath, _metadataParser);
                return new InspectedCandidate(inspection.Pages.Count, inspection.Metadata);
            }
            catch (Exception ex) when (ex is ArchiveSecurityException or InvalidDataException or IOException or NotSupportedException)
            {
                warnings.Add($"Failed to inspect '{candidate.SourcePath}': {ex.Message}");
                return null;
            }
        }

        var metadata = TryReadDirectoryComicInfo(candidate.SourcePath, warnings);
        return new InspectedCandidate(candidate.DirectoryPageCount, metadata);
    }

    private ComicInfoMetadata? TryReadFirstUnchangedArchiveComicInfo(List<ResolvedChapter> resolvedChapters, List<string> warnings)
    {
        var firstUnchangedArchive = resolvedChapters.FirstOrDefault(static r =>
            r.IsUnchanged && r.Chapter.StorageType == ChapterStorageType.Archive);
        if (firstUnchangedArchive is null)
        {
            return null;
        }

        try
        {
            var inspection = _archiveReader.Inspect(firstUnchangedArchive.Chapter.SourcePath, _metadataParser);
            return inspection.Metadata;
        }
        catch (Exception ex) when (ex is ArchiveSecurityException or InvalidDataException or IOException)
        {
            warnings.Add($"Failed to read ComicInfo.xml from archive '{firstUnchangedArchive.Chapter.SourcePath}': {ex.Message}");
            return null;
        }
    }

    private ComicInfoMetadata? TryReadFirstArchiveComicInfo(List<ChapterCandidate> candidates, List<string> warnings)
    {
        var firstArchive = candidates.FirstOrDefault(static c => c.StorageType == ChapterStorageType.Archive);
        if (firstArchive is null)
        {
            return null;
        }

        try
        {
            var inspection = _archiveReader.Inspect(firstArchive.SourcePath, _metadataParser);
            return inspection.Metadata;
        }
        catch (Exception ex) when (ex is ArchiveSecurityException or InvalidDataException or IOException)
        {
            warnings.Add($"Failed to read ComicInfo.xml from archive '{firstArchive.SourcePath}': {ex.Message}");
            return null;
        }
    }

    private ComicInfoMetadata? TryReadDirectoryComicInfo(string directoryPath, List<string> warnings)
    {
        var metadataPath = Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(static f => string.Equals(Path.GetFileName(f), ComicInfoFileName, StringComparison.OrdinalIgnoreCase));

        if (metadataPath is null)
        {
            return null;
        }

        try
        {
            var info = new FileInfo(metadataPath);
            var maxBytes = _archiveReader.SecurityOptions.MaxMetadataUncompressedBytes;
            if (info.Length > maxBytes)
            {
                warnings.Add($"Skipped '{metadataPath}' because it exceeds the maximum allowed metadata size ({maxBytes} bytes).");
                return null;
            }

            using var stream = new FileStream(metadataPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var bounded = new BoundedReadStream(stream, maxBytes, metadataPath);
            return _metadataParser.Parse(bounded);
        }
        catch (Exception ex) when (ex is ArchiveSecurityException or IOException)
        {
            warnings.Add($"Failed to read '{metadataPath}': {ex.Message}");
            return null;
        }
    }

    private static DirectoryImageStats ComputeDirectoryImageStats(string directoryPath)
    {
        var pageCount = 0;
        long totalBytes = 0;
        var latestUtc = DateTime.MinValue;

        foreach (var filePath in Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(filePath);
            var isImage = SupportedMediaFormats.IsSupportedReaderImageFile(filePath);
            var isComicInfo = string.Equals(fileName, ComicInfoFileName, StringComparison.OrdinalIgnoreCase);

            if (!isImage && !isComicInfo)
            {
                continue;
            }

            var info = new FileInfo(filePath);
            if (info.LastWriteTimeUtc > latestUtc)
            {
                latestUtc = info.LastWriteTimeUtc;
            }

            if (isImage)
            {
                pageCount++;
                totalBytes += info.Length;
            }
        }

        var modifiedUtc = latestUtc == DateTime.MinValue
            ? DateTimeOffset.UnixEpoch
            : TruncateToRoundtripUtc(latestUtc);

        return new DirectoryImageStats(pageCount, totalBytes, modifiedUtc);
    }

    private static bool IsChapterUnchanged(Chapter existing, ChapterCandidate candidate) =>
        existing.StorageType == candidate.StorageType &&
        existing.FileSizeBytes == candidate.FileSizeBytes &&
        existing.FileModifiedAtUtc.UtcDateTime == candidate.FileModifiedAtUtc.UtcDateTime &&
        string.Equals(existing.SourcePath, candidate.SourcePath, StringComparison.Ordinal);

    private static bool HasSeriesMetadataChanged(
        Series existing,
        string title,
        string? author,
        string? seriesName,
        string? tags,
        int? year,
        string? characters) =>
        !string.Equals(existing.Title, title, StringComparison.Ordinal) ||
        !string.Equals(existing.SortTitle, title, StringComparison.Ordinal) ||
        !string.Equals(existing.Author, author, StringComparison.Ordinal) ||
        !string.Equals(existing.SeriesName, seriesName, StringComparison.Ordinal) ||
        !string.Equals(existing.Tags, tags, StringComparison.Ordinal) ||
        existing.Year != year ||
        !string.Equals(existing.Characters, characters, StringComparison.Ordinal);

    private static DateTimeOffset TruncateToRoundtripUtc(DateTime utcTime)
    {
        var utc = DateTime.SpecifyKind(utcTime, DateTimeKind.Utc);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private static double? ParseDouble(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static double? TryParseVolumeNumber(string name)
    {
        var match = VolumeNumberRegex().Match(name);
        return match.Success ? ParseDouble(match.Groups[1].Value) : null;
    }

    private static double? TryParseChapterNumber(string name)
    {
        var match = ChapterNumberRegex().Match(name);
        if (match.Success)
        {
            return ParseDouble(match.Groups[1].Value);
        }

        // Strip any explicit volume prefix before falling back to a bare numeric token.
        var stripped = VolumeNumberRegex().Replace(name, " ");
        var bareMatch = BareNumberRegex().Match(stripped);
        return bareMatch.Success ? ParseDouble(bareMatch.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"(?:^|[\s._\-\(\[])(?:vol(?:ume)?|v)\.?\s*(\d+(?:\.\d+)?)(?=$|[\s._\-\)\]])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VolumeNumberRegex();

    [GeneratedRegex(@"(?:^|[\s._\-\(\[])(?:ch(?:apter)?|ep(?:isode)?|c|#)\.?\s*(\d+(?:\.\d+)?)(?=$|[\s._\-\)\]])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterNumberRegex();

    [GeneratedRegex(@"(?:^|[^\d.])(\d+(?:\.\d+)?)(?=$|[^\d.])", RegexOptions.CultureInvariant)]
    private static partial Regex BareNumberRegex();

    private sealed record ChapterCandidate(
        string ExternalId,
        string SourcePath,
        ChapterStorageType StorageType,
        string? VolumeName,
        double? VolumeNumber,
        long FileSizeBytes,
        DateTimeOffset FileModifiedAtUtc,
        int DirectoryPageCount = 0);

    private sealed record InspectedCandidate(int PageCount, ComicInfoMetadata? Metadata);

    private sealed record ResolvedChapter(Chapter Chapter, bool IsNew, bool IsUpdated, bool IsUnchanged);

    private readonly record struct DirectoryImageStats(int PageCount, long TotalBytes, DateTimeOffset LatestModifiedUtc);
}
