using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// <see cref="IMangaSource"/> implementation backed by the local filesystem (<c>CBZ</c>/<c>ZIP</c> archives and image folders).
/// </summary>
public sealed class LocalMangaSource : IMangaSource
{
    private readonly LocalArchiveReader _archiveReader;

    public LocalMangaSource(LocalArchiveReader? archiveReader = null)
    {
        _archiveReader = archiveReader ?? new LocalArchiveReader();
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

        return new LocalPageProvider(chapter, _archiveReader);
    }
}
