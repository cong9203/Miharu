using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Archives.Pdf;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// <see cref="IMangaSource"/> implementation backed by the local filesystem
/// (<c>CBZ</c>/<c>ZIP</c>/<c>CBR</c>/<c>CB7</c> archives, <c>PDF</c> documents, and image folders).
/// </summary>
public sealed class LocalMangaSource : IMangaSource
{
    private readonly LocalArchiveReader _archiveReader;
    private readonly Func<int>? _getRamCacheLimitMb;

    public LocalMangaSource(
        LocalArchiveReader? archiveReader = null,
        Func<int>? getRamCacheLimitMb = null)
    {
        _archiveReader = archiveReader ?? new LocalArchiveReader();
        _getRamCacheLimitMb = getRamCacheLimitMb;
    }

    /// <inheritdoc />
    public SourceType SourceType => SourceType.Local;

    /// <inheritdoc />
    public string Name => "Local Library";

    /// <inheritdoc />
    public IPageProvider CreatePageProvider(Chapter chapter)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        if (chapter.SourceType != SourceType.Local)
        {
            throw new NotSupportedException(
                $"LocalMangaSource cannot create a page provider for source type '{chapter.SourceType}'.");
        }

        if (chapter.StorageType == ChapterStorageType.Pdf ||
            (chapter.StorageType == ChapterStorageType.Archive && LocalArchiveReader.IsSupportedPdf(chapter.SourcePath)))
        {
            return new PdfPageProvider(chapter, _archiveReader.SecurityOptions);
        }

        int ramLimitMb = Math.Clamp(_getRamCacheLimitMb?.Invoke() ?? 256, 128, 1024);
        long solidBudgetBytes = Math.Min(ramLimitMb / 2L, 256L) * 1024L * 1024L;
        return new LocalPageProvider(chapter, _archiveReader, solidBudgetBytes);
    }
}
