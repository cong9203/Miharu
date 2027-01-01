using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Infrastructure.Imaging;

namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Provides ordered page listing and stream access for local <c>CBZ</c>/<c>ZIP</c>/<c>CBR</c>/<c>CB7</c>
/// archives and image folders. Uses a RAM-bounded sequential <see cref="SolidArchiveSession"/> for
/// solid <c>.cb7</c>/<c>.cbr</c> archives so consecutive page turns stay fast.
/// </summary>
public sealed class LocalPageProvider : IPageProvider, ISolidArchiveCacheProbe, IDisposable
{
    private readonly Chapter _chapter;
    private readonly LocalArchiveReader _archiveReader;
    private readonly long _solidSessionBudgetBytes;
    private readonly Lock _solidSessionLock = new();

    private SolidArchiveSession? _solidSession;
    private bool _solidSessionInitialized;
    private bool _disposed;

    public LocalPageProvider(
        Chapter chapter,
        LocalArchiveReader? archiveReader = null,
        long solidSessionBudgetBytes = 128L * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        if (chapter.StorageType is not (ChapterStorageType.Archive or ChapterStorageType.Directory))
        {
            throw new NotSupportedException(
                $"LocalPageProvider does not support storage type '{chapter.StorageType}'.");
        }

        _chapter = chapter;
        _archiveReader = archiveReader ?? new LocalArchiveReader();
        _solidSessionBudgetBytes = Math.Max(16L * 1024 * 1024, solidSessionBudgetBytes);
    }

    /// <inheritdoc />
    public bool IsSequentialSolidArchive
    {
        get
        {
            if (_chapter.StorageType != ChapterStorageType.Archive)
            {
                return false;
            }

            try
            {
                return GetOrCreateSolidSession() is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <inheritdoc />
    public bool TryOpenCachedPageStream(PageEntry page, out Stream? stream)
    {
        ArgumentNullException.ThrowIfNull(page);
        stream = null;

        if (_chapter.StorageType != ChapterStorageType.Archive)
        {
            return false;
        }

        SolidArchiveSession? session;
        lock (_solidSessionLock)
        {
            if (_disposed || _solidSession is null)
            {
                return false;
            }

            session = _solidSession;
        }

        return session.TryGetCachedEntryStream(page.RelativePath, out stream);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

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
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_chapter.StorageType == ChapterStorageType.Archive)
        {
            SolidArchiveSession? solidSession = GetOrCreateSolidSession();
            if (solidSession is not null)
            {
                Stream solidStream = solidSession.OpenEntryStream(page.RelativePath, cancellationToken);
                return Task.FromResult(solidStream);
            }

            Stream stream = _archiveReader.OpenEntryStream(_chapter.SourcePath, page.RelativePath);
            return Task.FromResult(stream);
        }

        string fullPath = ResolveSafeDirectoryPath(_chapter.SourcePath, page.RelativePath);
        Stream fileStream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        return Task.FromResult(fileStream);
    }

    public void Dispose()
    {
        lock (_solidSessionLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _solidSession?.Dispose();
            _solidSession = null;
        }
    }

    private SolidArchiveSession? GetOrCreateSolidSession()
    {
        lock (_solidSessionLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_solidSessionInitialized)
            {
                _solidSessionInitialized = true;
                _solidSession = _archiveReader.TryCreateSolidSession(_chapter.SourcePath, _solidSessionBudgetBytes);
            }

            return _solidSession;
        }
    }

    private static List<PageEntry> GetDirectoryPages(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Chapter directory '{directoryPath}' was not found.");
        }

        var files = Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly)
            .Where(SupportedMediaFormats.IsSupportedReaderImageFile)
            .OrderBy(Path.GetFileName, NaturalStringComparer.OrdinalIgnoreCase)
            .ToList();

        var pages = new List<PageEntry>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            var info = new FileInfo(files[i]);
            pages.Add(new PageEntry(i, info.Name, info.Name, info.Length));
        }

        return pages;
    }

    private static string ResolveSafeDirectoryPath(string baseDirectory, string relativePath)
    {
        string normalized = ArchiveSecurityGuard.ValidateEntryPath(relativePath);
        string fullBase = Path.GetFullPath(baseDirectory);
        string baseWithSeparator = fullBase.EndsWith(Path.DirectorySeparatorChar)
            ? fullBase
            : fullBase + Path.DirectorySeparatorChar;
        string combined = Path.GetFullPath(Path.Combine(fullBase, normalized.Replace('/', Path.DirectorySeparatorChar)));

        if (!combined.StartsWith(baseWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArchiveSecurityException($"Resolved page path '{relativePath}' escapes chapter directory.");
        }

        return combined;
    }
}
