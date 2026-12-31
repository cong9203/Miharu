using Miharu.Core.Models;
using Miharu.Infrastructure.Scanning;

namespace Miharu.Infrastructure.Tests;

public sealed class LibraryFolderWatcherTests : IDisposable
{
    private readonly string _tempDir;

    public LibraryFolderWatcherTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-watcher-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"D:\Manga\Series\ch01.cbz", WatcherChangeTypes.Created, true)]
    [InlineData(@"D:\Manga\Series\ch01.cb7", WatcherChangeTypes.Created, true)]
    [InlineData(@"D:\Manga\Series\ch01.cbr", WatcherChangeTypes.Changed, true)]
    [InlineData(@"D:\Manga\Series\ch01.pdf", WatcherChangeTypes.Created, true)]
    [InlineData(@"D:\Manga\Series\001.webp", WatcherChangeTypes.Created, true)]
    [InlineData(@"D:\Manga\Series\ComicInfo.xml", WatcherChangeTypes.Changed, true)]
    [InlineData(@"D:\Manga\Series\comicinfo.xml", WatcherChangeTypes.Created, true)]
    [InlineData(@"D:\Manga\Series\NewChapter", WatcherChangeTypes.Deleted, true)]
    [InlineData(@"D:\Manga\Series\ch01.cbz.miharu.tmp", WatcherChangeTypes.Created, false)]
    [InlineData(@"D:\Manga\Series\ComicInfo.xml.tmp", WatcherChangeTypes.Created, false)]
    [InlineData(@"D:\Manga\Series\download.part", WatcherChangeTypes.Changed, false)]
    [InlineData(@"D:\Manga\Series\file.crdownload", WatcherChangeTypes.Created, false)]
    [InlineData(@"D:\Manga\Series\file.download", WatcherChangeTypes.Created, false)]
    [InlineData(@"D:\Manga\Series\Thumbs.db", WatcherChangeTypes.Changed, false)]
    [InlineData(@"D:\Manga\Series\desktop.ini", WatcherChangeTypes.Changed, false)]
    [InlineData(@"D:\Manga\Series\~temp.cbz", WatcherChangeTypes.Created, false)]
    [InlineData(@"D:\Manga\Series\notes.txt", WatcherChangeTypes.Created, false)]
    public void IsRelevantPath_FiltersTempAndSystemFilesCorrectly(string path, WatcherChangeTypes changeType, bool expected)
    {
        Assert.Equal(expected, LibraryFolderWatcherService.IsRelevantPath(path, changeType));
    }

    [Fact]
    public async ValueTask UpdateRoots_CoalescesBurstWritesAndIsolatesMissingRoots()
    {
        string healthyRootPath = Path.Combine(_tempDir, "Healthy");
        Directory.CreateDirectory(healthyRootPath);
        string missingRootPath = Path.Combine(_tempDir, "MissingRootDoesNotExist");

        var healthyRoot = new LibraryRoot(Guid.NewGuid(), "Healthy", healthyRootPath, SourceType.Local, DateTimeOffset.UtcNow);
        var missingRoot = new LibraryRoot(Guid.NewGuid(), "Missing", missingRootPath, SourceType.Local, DateTimeOffset.UtcNow);

        int eventCount = 0;
        Guid[]? lastRoots = null;
        var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var watcher = new LibraryFolderWatcherService(debounceWindow: TimeSpan.FromMilliseconds(200));
        watcher.FoldersChanged += (_, e) =>
        {
            Interlocked.Increment(ref eventCount);
            lastRoots = e.RootIds.ToArray();
            signal.TrySetResult(true);
        };

        watcher.UpdateRoots([missingRoot, healthyRoot]);

        // Write a burst of 3 files rapidly; they must coalesce into a single event.
        await File.WriteAllTextAsync(Path.Combine(healthyRootPath, "01.cbz"), "a", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(healthyRootPath, "02.cbz"), "b", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(healthyRootPath, "03.cbz"), "c", TestContext.Current.CancellationToken);

        Task completed = await Task.WhenAny(signal.Task, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Same(signal.Task, completed);

        // Wait slightly longer to confirm no duplicate bursts fire.
        await Task.Delay(TimeSpan.FromMilliseconds(350), TestContext.Current.CancellationToken);
        Assert.Equal(1, Volatile.Read(ref eventCount));
        Assert.NotNull(lastRoots);
        Assert.Equal([healthyRoot.Id], lastRoots);
    }

    [Fact]
    public async ValueTask SuppressPath_AbsorbsSelfTriggeredWritesIncludingGraceWindow()
    {
        string rootPath = Path.Combine(_tempDir, "SuppressedRoot");
        Directory.CreateDirectory(rootPath);
        string targetFile = Path.Combine(rootPath, "SelfWritten.cbz");

        var root = new LibraryRoot(Guid.NewGuid(), "Suppressed", rootPath, SourceType.Local, DateTimeOffset.UtcNow);
        int eventCount = 0;

        using var watcher = new LibraryFolderWatcherService(debounceWindow: TimeSpan.FromMilliseconds(150));
        watcher.FoldersChanged += (_, _) => Interlocked.Increment(ref eventCount);
        watcher.UpdateRoots([root]);

        using (watcher.SuppressPath(targetFile, postReleaseGrace: TimeSpan.FromMilliseconds(600)))
        {
            await File.WriteAllTextAsync(targetFile, "suppressed-content", TestContext.Current.CancellationToken);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(450), TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref eventCount));
    }
}
