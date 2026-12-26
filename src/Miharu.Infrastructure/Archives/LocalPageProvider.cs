using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Provides ordered page listing and stream access for local <c>CBZ</c>/<c>ZIP</c> archives and image folders.
/// </summary>
public sealed class LocalPageProvider : IPageProvider
{
    private readonly Chapter _chapter;
    private readonly LocalArchiveReader _archiveReader;

    public LocalPageProvider(Chapter chapter, LocalArchiveReader? archiveReader = null)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        if (chapter.StorageType is not (ChapterStorageType.Archive or ChapterStorageType.Directory))
        {
            throw new NotSupportedException(
                $"LocalPageProvider does not support storage type '{chapter.StorageType}'.");
        }

        _chapter = chapter;
        _archiveReader = archiveReader ?? new LocalArchiveReader();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_chapter.StorageType == ChapterStorageType.Archive)
        {
            var inspection = _archiveReader.Inspect(_chapter.SourcePath);
            return Task.FromResult(inspection.Pages);
        }

        return Task.FromResult<IReadOnlyList<PageEntry>>(GetDirectoryPages(_chapter.SourcePath));
    }

    /// <inheritdoc />
    public Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();

        if (_chapter.StorageType == ChapterStorageType.Archive)
        {
            var stream = _archiveReader.OpenEntryStream(_chapter.SourcePath, page.RelativePath);
            return Task.FromResult(stream);
        }

        var fullPath = ResolveSafeDirectoryPath(_chapter.SourcePath, page.RelativePath);
        Stream fileStream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        return Task.FromResult(fileStream);
    }

    private static List<PageEntry> GetDirectoryPages(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Chapter directory '{directoryPath}' was not found.");
        }

        var files = Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly)
            .Where(LocalArchiveReader.IsSupportedImage)
            .OrderBy(Path.GetFileName, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        var pages = new List<PageEntry>(files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            var info = new FileInfo(files[i]);
            pages.Add(new PageEntry(i, info.Name, info.Name, info.Length));
        }

        return pages;
    }

    private static string ResolveSafeDirectoryPath(string baseDirectory, string relativePath)
    {
        var normalized = ArchiveSecurityGuard.ValidateEntryPath(relativePath);
        var fullBase = Path.GetFullPath(baseDirectory);
        var baseWithSeparator = fullBase.EndsWith(Path.DirectorySeparatorChar)
            ? fullBase
            : fullBase + Path.DirectorySeparatorChar;
        var combined = Path.GetFullPath(Path.Combine(fullBase, normalized.Replace('/', Path.DirectorySeparatorChar)));

        if (!combined.StartsWith(baseWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArchiveSecurityException($"Resolved page path '{relativePath}' escapes chapter directory.");
        }

        return combined;
    }
}
