using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Miharu.Core.Downloads;
using Miharu.Core.Models;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Metadata;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Tests;

public sealed class DownloaderInfrastructureTests : IAsyncLifetime
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private SqliteConnectionFactory _connectionFactory = null!;
    private SqliteDatabaseInitializer _initializer = null!;
    private SqliteDownloadQueueRepository _repository = null!;

    public DownloaderInfrastructureTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-downloader-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "miharu.db");
    }

    public async ValueTask InitializeAsync()
    {
        var pathProvider = DefaultDatabasePathProvider.ForPath(_dbPath, StorageMode.Portable);
        _connectionFactory = new SqliteConnectionFactory(pathProvider, pooling: false);
        _initializer = new SqliteDatabaseInitializer(_connectionFactory);
        await _initializer.InitializeAsync(TestContext.Current.CancellationToken);
        _repository = new SqliteDownloadQueueRepository(_connectionFactory);
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async ValueTask SqliteRepository_CrudAndStartupRecovery_TransitionsInterruptedJobsToPaused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        DownloadJob downloadingJob = CreateSampleJob(DownloadJobStatus.Downloading, now.AddMinutes(-3), tags: ["Original", "Fantasy"]);
        DownloadJob packagingJob = CreateSampleJob(DownloadJobStatus.Packaging, now.AddMinutes(-2));
        DownloadJob queuedJob = CreateSampleJob(DownloadJobStatus.Queued, now.AddMinutes(-1));
        DownloadJob completedJob = CreateSampleJob(DownloadJobStatus.Completed, now) with
        {
            OutputPath = Path.Combine(_tempDir, "done.cbz"),
            CompletedAtUtc = now
        };

        await _repository.InsertJobAsync(downloadingJob, ct);
        await _repository.InsertJobAsync(packagingJob, ct);
        await _repository.InsertJobAsync(queuedJob, ct);
        await _repository.InsertJobAsync(completedJob, ct);

        int recovered = await _repository.TransitionInterruptedJobsToPausedAsync(ct);
        Assert.Equal(2, recovered);

        DownloadJob? reloadedDownloading = await _repository.GetJobByIdAsync(downloadingJob.Id, ct);
        DownloadJob? reloadedPackaging = await _repository.GetJobByIdAsync(packagingJob.Id, ct);
        DownloadJob? reloadedQueued = await _repository.GetJobByIdAsync(queuedJob.Id, ct);
        DownloadJob? reloadedCompleted = await _repository.GetJobByIdAsync(completedJob.Id, ct);

        Assert.NotNull(reloadedDownloading);
        Assert.Equal(DownloadJobStatus.Paused, reloadedDownloading.Status);
        Assert.Equal(["Original", "Fantasy"], reloadedDownloading.Tags);

        Assert.NotNull(reloadedPackaging);
        Assert.Equal(DownloadJobStatus.Paused, reloadedPackaging.Status);

        Assert.NotNull(reloadedQueued);
        Assert.Equal(DownloadJobStatus.Queued, reloadedQueued.Status);

        Assert.NotNull(reloadedCompleted);
        Assert.Equal(DownloadJobStatus.Completed, reloadedCompleted.Status);

        int clearedCompleted = await _repository.DeleteCompletedJobsAsync(ct);
        Assert.Equal(1, clearedCompleted);
        Assert.Null(await _repository.GetJobByIdAsync(completedJob.Id, ct));
        Assert.Equal(3, (await _repository.GetAllJobsAsync(ct)).Count);

        await _repository.DeleteJobAsync(queuedJob.Id, ct);
        Assert.Equal(2, (await _repository.GetAllJobsAsync(ct)).Count);
    }

    [Theory]
    [InlineData(DownloadOutputFormat.Cbz, ".cbz")]
    [InlineData(DownloadOutputFormat.Zip, ".zip")]
    public async ValueTask DownloadPostProcessor_PackagesStoreArchiveWithComicInfoXmlAndCleansStaging(
        DownloadOutputFormat format,
        string expectedExtension)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string stagingDir = Path.Combine(_tempDir, $"stage-{Guid.NewGuid():N}");
        string outputRoot = Path.Combine(_tempDir, $"out-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        byte[] page1Bytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        byte[] page2Bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x10, 0x20, 0x30, 0x40];
        string staged1 = Path.Combine(stagingDir, "p1.jpg");
        string staged2 = Path.Combine(stagingDir, "p2.png");
        await File.WriteAllBytesAsync(staged1, page1Bytes, ct);
        await File.WriteAllBytesAsync(staged2, page2Bytes, ct);

        DownloadJob job = CreateSampleJob(DownloadJobStatus.Packaging, DateTimeOffset.UtcNow) with
        {
            WorkingDirectory = stagingDir,
            Title = "Test: Gallery *01*",
            Artist = "Sample Artist",
            Tags = ["Sci-Fi", "Mecha"],
            ExternalItemId = "998877",
            SiteName = "Hitomi.la",
            Summary = "Short test description."
        };

        var executionResult = new DownloadSourceExecutionResult(
            StagedFiles:
            [
                new DownloadStagedFile(staged1, "first_page.jpg"),
                new DownloadStagedFile(staged2, "second_page.png")
            ],
            Title: job.Title,
            Artist: job.Artist,
            Tags: job.Tags,
            ExternalItemId: job.ExternalItemId,
            SiteName: job.SiteName,
            Summary: job.Summary);

        var postProcessor = new DownloadPostProcessor();
        var options = new DownloadPostProcessOptions(
            BaseDownloadDirectory: outputRoot,
            FileNamingFormat: DownloadFileNamingFormat.NumberPlusOriginal,
            GenerateComicInfoXml: true,
            OutputFormat: format,
            SubfolderPattern: "{Artist}/{Id} - {Title}");

        string archivePath = await postProcessor.ProcessAsync(job, executionResult, options, ct);

        Assert.True(File.Exists(archivePath));
        Assert.EndsWith(expectedExtension, archivePath, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(stagingDir));

        await using var stream = File.OpenRead(archivePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(3, archive.Entries.Count);

        ZipArchiveEntry? entry1 = archive.GetEntry("001 - first_page.jpg");
        ZipArchiveEntry? entry2 = archive.GetEntry("002 - second_page.png");
        ZipArchiveEntry? comicEntry = archive.GetEntry("ComicInfo.xml");

        Assert.NotNull(entry1);
        Assert.NotNull(entry2);
        Assert.NotNull(comicEntry);

        // Store mode (CompressionLevel.NoCompression) stores exact uncompressed byte length.
        Assert.Equal(page1Bytes.Length, entry1.Length);
        Assert.Equal(entry1.Length, entry1.CompressedLength);
        Assert.Equal(page2Bytes.Length, entry2.Length);
        Assert.Equal(entry2.Length, entry2.CompressedLength);

        var parser = new ComicInfoXmlParser();
        await using Stream xmlStream = comicEntry.Open();
        ComicInfoMetadata? parsed = parser.Parse(xmlStream);
        Assert.NotNull(parsed);
        Assert.Equal("Test: Gallery *01*", parsed.Title);
        Assert.Equal("Sample Artist", parsed.Writer);
        Assert.Equal("Sample Artist", parsed.Penciller);
        Assert.Equal("Sci-Fi, Mecha", parsed.Tags);
        Assert.Equal(2, parsed.PageCount);
        Assert.Equal("Short test description.", parsed.Summary);
    }

    [Fact]
    public async ValueTask DownloadPostProcessor_NoCompression_DisambiguatesCollisionWithoutClobbering()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string outputRoot = Path.Combine(_tempDir, $"uncompressed-{Guid.NewGuid():N}");
        var postProcessor = new DownloadPostProcessor();

        string stage1 = Path.Combine(_tempDir, $"stage-a-{Guid.NewGuid():N}");
        string stage2 = Path.Combine(_tempDir, $"stage-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage1);
        Directory.CreateDirectory(stage2);

        string file1 = Path.Combine(stage1, "a.jpg");
        string file2 = Path.Combine(stage2, "b.jpg");
        await File.WriteAllBytesAsync(file1, [1, 2, 3, 4], ct);
        await File.WriteAllBytesAsync(file2, [5, 6, 7, 8], ct);

        var options = new DownloadPostProcessOptions(
            BaseDownloadDirectory: outputRoot,
            FileNamingFormat: DownloadFileNamingFormat.Number,
            GenerateComicInfoXml: false,
            OutputFormat: DownloadOutputFormat.NoCompression,
            SubfolderPattern: "{Title}");

        DownloadJob job1 = CreateSampleJob(DownloadJobStatus.Packaging, DateTimeOffset.UtcNow) with
        {
            WorkingDirectory = stage1,
            Title = "Same Title"
        };
        string firstDir = await postProcessor.ProcessAsync(
            job1,
            new DownloadSourceExecutionResult([new DownloadStagedFile(file1, "a.jpg")], "Same Title", null, []),
            options,
            ct);

        DownloadJob job2 = CreateSampleJob(DownloadJobStatus.Packaging, DateTimeOffset.UtcNow) with
        {
            WorkingDirectory = stage2,
            Title = "Same Title"
        };
        string secondDir = await postProcessor.ProcessAsync(
            job2,
            new DownloadSourceExecutionResult([new DownloadStagedFile(file2, "b.jpg")], "Same Title", null, []),
            options,
            ct);

        Assert.NotEqual(firstDir, secondDir);
        Assert.True(File.Exists(Path.Combine(firstDir, "001.jpg")));
        Assert.True(File.Exists(Path.Combine(secondDir, "001.jpg")));
        Assert.EndsWith(" (2)", secondDir, StringComparison.Ordinal);
    }

    [Fact]
    public void GalleryDlDownloadHandler_ParseProbeJson_ExtractsUnicodeMetadataAndCount()
    {
        const string probeJson = """
            [
              [2, {
                "category": "hitomi",
                "gallery_id": 2910455,
                "title": "テスト作品タイトル",
                "artist": ["Artist One", "Artist Two"],
                "tags": ["fantasy", "full color"],
                "count": 24
              }],
              [3, "https://example.invalid/1.webp", {"num": 1}],
              [3, "https://example.invalid/2.webp", {"num": 2}]
            ]
            """;

        GalleryDlDownloadHandler.ProbeMetadata? metadata = GalleryDlDownloadHandler.ParseProbeJson(probeJson);
        Assert.NotNull(metadata);
        Assert.Equal("テスト作品タイトル", metadata.Title);
        Assert.Equal("Artist One, Artist Two", metadata.Artist);
        Assert.Equal(["fantasy", "full color"], metadata.Tags);
        Assert.Equal(24, metadata.TotalPages);
        Assert.Equal("2910455", metadata.ExternalItemId);
        Assert.Equal("hitomi", metadata.SiteName);
    }

    [Fact]
    public async ValueTask GalleryDlToolManager_UsesCodebergApiAndSelectsWindowsX64AssetStrictly()
    {
        Assert.Equal("https://codeberg.org/mikf/gallery-dl", GalleryDlToolManager.RepositoryUrl);
        Assert.Equal("https://codeberg.org/api/v1/repos/mikf/gallery-dl/releases/latest", GalleryDlToolManager.LatestReleaseApiUrl);

        const string codebergJson = """
            {
              "tag_name": "v1.32.23",
              "name": "v1.32.23",
              "assets": [
                {
                  "name": "gallery-dl_x86.exe",
                  "browser_download_url": "https://codeberg.org/mikf/gallery-dl/releases/download/v1.32.23/gallery-dl_x86.exe"
                },
                {
                  "name": "gallery-dl.bin",
                  "browser_download_url": "https://codeberg.org/mikf/gallery-dl/releases/download/v1.32.23/gallery-dl.bin"
                },
                {
                  "name": "gallery-dl.exe.sig",
                  "browser_download_url": "https://codeberg.org/mikf/gallery-dl/releases/download/v1.32.23/gallery-dl.exe.sig"
                },
                {
                  "name": "gallery-dl.exe",
                  "browser_download_url": "https://codeberg.org/mikf/gallery-dl/releases/download/v1.32.23/gallery-dl.exe"
                }
              ]
            }
            """;

        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(codebergJson));
        (string version, string downloadUrl) = await GalleryDlToolManager
            .ParseLatestReleasePayloadAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal("1.32.23", version);
        Assert.Equal(
            "https://codeberg.org/mikf/gallery-dl/releases/download/v1.32.23/gallery-dl.exe",
            downloadUrl);
    }

    [Fact]
    public async ValueTask DownloadQueueService_CompletesJobAndPreservesCompletedFilesUnlessExplicitlyConfirmed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string stagingRoot = Path.Combine(_tempDir, "queue-staging");
        string downloadRoot = Path.Combine(_tempDir, "queue-output");
        var postProcessor = new DownloadPostProcessor();
        var completedTcs = new TaskCompletionSource<DownloadJob>(TaskCreationOptions.RunContinuationsAsynchronously);

        int configuredConcurrency = 1;
        using var queueService = new DownloadQueueService(
            _repository,
            [new FakeSourceHandler()],
            postProcessor,
            () => new DownloadRuntimeSettings(
                BaseDownloadDirectory: downloadRoot,
                FileNamingFormat: DownloadFileNamingFormat.Number,
                GenerateComicInfoXml: true,
                MaxConcurrentDownloads: configuredConcurrency,
                PixivRule: DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.Pixiv),
                MangaDexRule: DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.MangaDex),
                HitomiRule: DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.Hitomi),
                OtherRule: DownloadPathTemplateResolver.GetDefaultRule(DownloadSourceKind.GalleryDl)),
            stagingRootDirectory: stagingRoot);

        queueService.JobCompleted += (_, completed) => completedTcs.TrySetResult(completed);
        await queueService.InitializeAsync(ct);

        // Live concurrency update must never throw SemaphoreFullException.
        configuredConcurrency = 6;
        queueService.NotifySettingsChanged();
        configuredConcurrency = 2;
        queueService.NotifySettingsChanged();

        Assert.True(DownloadUrlClassifier.TryClassify("https://www.pixiv.net/artworks/777888", out ClassifiedDownloadUrl? classified));
        (DownloadJob enqueued, bool duplicate) = await queueService.EnqueueAsync(classified!, cancellationToken: ct);
        Assert.False(duplicate);

        DownloadJob finished = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(enqueued.Id, finished.Id);
        Assert.Equal(DownloadJobStatus.Completed, finished.Status);
        Assert.NotNull(finished.OutputPath);
        Assert.True(Directory.Exists(finished.OutputPath));
        Assert.True(File.Exists(Path.Combine(finished.OutputPath, "001.jpg")));

        // Removing completed history row with deleteCompletedOutputFiles=false MUST keep files on disk.
        await queueService.CancelOrRemoveAsync(finished.Id, deleteCompletedOutputFiles: false, cancellationToken: ct);
        Assert.Null(await _repository.GetJobByIdAsync(finished.Id, ct));
        Assert.True(Directory.Exists(finished.OutputPath));
    }

    private DownloadJob CreateSampleJob(
        DownloadJobStatus status,
        DateTimeOffset createdUtc,
        IReadOnlyList<string>? tags = null)
    {
        Guid id = Guid.NewGuid();
        return new DownloadJob(
            Id: id,
            SourceKind: DownloadSourceKind.Pixiv,
            SourceUrl: $"https://www.pixiv.net/artworks/{Random.Shared.Next(100000, 999999)}",
            Title: "Sample Job",
            Artist: "Sample Artist",
            Tags: tags ?? [],
            ThumbnailPath: null,
            WorkingDirectory: Path.Combine(_tempDir, $"work-{id:N}"),
            OutputPath: null,
            Status: status,
            TotalPages: 10,
            CompletedPages: 3,
            DownloadedBytes: 512_000,
            ErrorMessage: null,
            CreatedAtUtc: createdUtc,
            UpdatedAtUtc: createdUtc,
            CompletedAtUtc: null,
            ExternalItemId: "12345",
            ChapterLabel: null,
            SiteName: "Pixiv",
            Summary: null);
    }

    [Fact]
    public async ValueTask GalleryDlToolManager_QuickStatusAndVersionCache_WorkAndInvalidateOnChange()
    {
        string fakeExePath = Path.Combine(_tempDir, "fake-gallery-dl.exe");
        using var manager = new GalleryDlToolManager(fakeExePath);

        // Missing file -> NotInstalled synchronously.
        GalleryDlToolStatus missing = manager.GetQuickInstalledStatus();
        Assert.Equal(GalleryDlInstallState.NotInstalled, missing.State);
        Assert.Null(missing.InstalledVersion);

        // Present file -> UpToDate synchronously without spawning a subprocess.
        await File.WriteAllBytesAsync(fakeExePath, [0x4D, 0x5A, 0x90, 0x00], TestContext.Current.CancellationToken);
        GalleryDlToolStatus quickPresent = manager.GetQuickInstalledStatus();
        Assert.Equal(GalleryDlInstallState.UpToDate, quickPresent.State);
        Assert.Null(quickPresent.InstalledVersion);

        // Create a real tiny cmd script or verify cache invalidation via deletion:
        // deleting the executable immediately resets quick status back to NotInstalled.
        File.Delete(fakeExePath);
        GalleryDlToolStatus afterDelete = manager.GetQuickInstalledStatus();
        Assert.Equal(GalleryDlInstallState.NotInstalled, afterDelete.State);
        Assert.Null(afterDelete.InstalledVersion);
    }

    [Fact]
    public async ValueTask GalleryDlToolManager_CachesVersionAcrossCallsAndInvalidatesOnFileModification()
    {
        string cmdPath = Path.Combine(_tempDir, "gallery-dl-mock.cmd");
        await File.WriteAllTextAsync(cmdPath, "@echo off\r\necho 1.29.0\r\n", TestContext.Current.CancellationToken);

        using var manager = new GalleryDlToolManager(cmdPath);

        GalleryDlToolStatus first = await manager.GetInstalledStatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal(GalleryDlInstallState.UpToDate, first.State);
        Assert.Equal("1.29.0", first.InstalledVersion);

        // Quick check now surfaces cached version instantaneously.
        GalleryDlToolStatus quickCached = manager.GetQuickInstalledStatus();
        Assert.Equal(GalleryDlInstallState.UpToDate, quickCached.State);
        Assert.Equal("1.29.0", quickCached.InstalledVersion);

        // Replace script with new version and different size/timestamp -> cache invalidates automatically.
        await Task.Delay(50, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(cmdPath, "@echo off\r\necho 1.30.2\r\nrem updated\r\n", TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(cmdPath, DateTime.UtcNow.AddSeconds(5));

        GalleryDlToolStatus afterUpdate = manager.GetQuickInstalledStatus();
        Assert.Equal(GalleryDlInstallState.UpToDate, afterUpdate.State);
        Assert.Null(afterUpdate.InstalledVersion);

        GalleryDlToolStatus reprobed = await manager.GetInstalledStatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal(GalleryDlInstallState.UpToDate, reprobed.State);
        Assert.Equal("1.30.2", reprobed.InstalledVersion);
    }

    [Fact]
    public async ValueTask DownloadQueueService_MoveToTop_PersistsPriorityAndDispatchesPrioritizedJobFirst()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var startedOrder = new List<Guid>();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new OrderedFakeHandler(startedOrder, firstStarted, releaseFirst);
        var settings = new DownloadRuntimeSettings(
            BaseDownloadDirectory: Path.Combine(_tempDir, "priority-out"),
            FileNamingFormat: DownloadFileNamingFormat.Number,
            GenerateComicInfoXml: false,
            MaxConcurrentDownloads: 1,
            PixivRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            MangaDexRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            HitomiRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            OtherRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"));

        using var service = new DownloadQueueService(
            _repository,
            [handler],
            new DownloadPostProcessor(),
            () => settings,
            Path.Combine(_tempDir, "priority-stage"));

        int completedCount = 0;
        service.JobCompleted += (_, _) =>
        {
            if (Interlocked.Increment(ref completedCount) == 3)
            {
                allCompleted.TrySetResult();
            }
        };

        await service.InitializeAsync(ct);

        (DownloadJob job1, _) = await service.EnqueueAsync(new ClassifiedDownloadUrl(DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/101", "Pixiv", "101", "First"), cancellationToken: ct);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        (DownloadJob job2, _) = await service.EnqueueAsync(new ClassifiedDownloadUrl(DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/102", "Pixiv", "102", "Second"), cancellationToken: ct);
        (DownloadJob job3, _) = await service.EnqueueAsync(new ClassifiedDownloadUrl(DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/103", "Pixiv", "103", "Third"), cancellationToken: ct);

        // Moving an actively downloading job must be a no-op returning false.
        Assert.False(await service.MoveToTopAsync(job1.Id, ct));

        // Promote job3 above job2 and verify SQLite persisted the higher QueuePriority.
        Assert.True(await service.MoveToTopAsync(job3.Id, ct));
        DownloadJob? persistedJob3 = await _repository.GetJobByIdAsync(job3.Id, ct);
        Assert.NotNull(persistedJob3);
        Assert.True(persistedJob3.QueuePriority > 0);

        releaseFirst.TrySetResult();
        await allCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        // Job 1 started first, then promoted Job 3 MUST have dispatched before Job 2.
        Assert.Equal([job1.Id, job3.Id, job2.Id], startedOrder);
        Assert.False(await service.MoveToTopAsync(job3.Id, ct));
    }

    [Fact]
    public async ValueTask DownloadQueueService_ConcurrentEnqueue_DeduplicatesIdenticalUrlsWithZeroDeadlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var slowRepo = new SlowInsertDownloadQueueRepository(_repository, TimeSpan.FromMilliseconds(50));
        var settings = new DownloadRuntimeSettings(
            BaseDownloadDirectory: Path.Combine(_tempDir, "race-out"),
            FileNamingFormat: DownloadFileNamingFormat.Number,
            GenerateComicInfoXml: false,
            MaxConcurrentDownloads: 1,
            PixivRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            MangaDexRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            HitomiRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            OtherRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"));

        using var service = new DownloadQueueService(
            slowRepo,
            [],
            new DownloadPostProcessor(),
            () => settings,
            Path.Combine(_tempDir, "race-stage"));

        int jobsChangedCount = 0;
        service.JobsChanged += (_, _) => Interlocked.Increment(ref jobsChangedCount);

        var target = new ClassifiedDownloadUrl(
            DownloadSourceKind.Pixiv,
            "https://www.pixiv.net/artworks/999001",
            "Pixiv",
            "999001",
            "Concurrent Test");

        var tasks = Enumerable.Range(0, 20)
            .Select(_ => service.EnqueueAsync(target, cancellationToken: ct))
            .ToArray();

        (DownloadJob Job, bool WasAlreadyActive)[] results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.Equal(1, results.Count(static r => !r.WasAlreadyActive));
        Assert.Equal(19, results.Count(static r => r.WasAlreadyActive));
        Guid winnerId = results[0].Job.Id;
        Assert.All(results, r => Assert.Equal(winnerId, r.Job.Id));
        Assert.Equal(1, slowRepo.InsertCount);
        Assert.Equal(1, jobsChangedCount);

        IReadOnlyList<DownloadJob> persisted = await _repository.GetAllJobsAsync(ct);
        Assert.Single(persisted);
        Assert.Equal(winnerId, persisted[0].Id);

        service.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.EnqueueAsync(target, cancellationToken: ct));
    }

    private sealed class SlowInsertDownloadQueueRepository(IDownloadQueueRepository inner, TimeSpan delay) : IDownloadQueueRepository
    {
        private int _insertCount;
        public int InsertCount => Volatile.Read(ref _insertCount);

        public Task<IReadOnlyList<DownloadJob>> GetAllJobsAsync(CancellationToken cancellationToken = default) => inner.GetAllJobsAsync(cancellationToken);
        public Task<DownloadJob?> GetJobByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetJobByIdAsync(id, cancellationToken);

        public async Task InsertJobAsync(DownloadJob job, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _insertCount);
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            await inner.InsertJobAsync(job, cancellationToken).ConfigureAwait(false);
        }

        public Task UpdateJobAsync(DownloadJob job, CancellationToken cancellationToken = default) => inner.UpdateJobAsync(job, cancellationToken);
        public Task UpdateJobPriorityAsync(Guid id, int queuePriority, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default) => inner.UpdateJobPriorityAsync(id, queuePriority, updatedAtUtc, cancellationToken);
        public Task<int> TransitionInterruptedJobsToPausedAsync(CancellationToken cancellationToken = default) => inner.TransitionInterruptedJobsToPausedAsync(cancellationToken);
        public Task DeleteJobAsync(Guid id, CancellationToken cancellationToken = default) => inner.DeleteJobAsync(id, cancellationToken);
        public Task<int> DeleteCompletedJobsAsync(CancellationToken cancellationToken = default) => inner.DeleteCompletedJobsAsync(cancellationToken);
    }

    [Fact]
    public async ValueTask DownloadQueueService_Lifecycle_PauseResumeFailureRetryAndCancelCleanup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new FlakyFakeHandler(started, blockFirstRun: true, failNextRun: true);

        var settings = new DownloadRuntimeSettings(
            BaseDownloadDirectory: Path.Combine(_tempDir, "lifecycle-out"),
            FileNamingFormat: DownloadFileNamingFormat.Number,
            GenerateComicInfoXml: false,
            MaxConcurrentDownloads: 1,
            PixivRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            MangaDexRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            HitomiRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"),
            OtherRule: new DownloadSourceRule(DownloadOutputFormat.NoCompression, "{Title}"));

        using var service = new DownloadQueueService(
            _repository,
            [handler],
            new DownloadPostProcessor(),
            () => settings,
            Path.Combine(_tempDir, "lifecycle-stage"));

        service.JobUpdated += (_, args) =>
        {
            if (args.Job.Status == DownloadJobStatus.Paused)
            {
                pausedTcs.TrySetResult();
            }
        };
        service.JobFailed += (_, _) => failed.TrySetResult();
        service.JobCompleted += (_, _) => completed.TrySetResult();

        await service.InitializeAsync(ct);

        (DownloadJob job, _) = await service.EnqueueAsync(
            new ClassifiedDownloadUrl(DownloadSourceKind.Pixiv, "https://www.pixiv.net/artworks/901", "Pixiv", "901", "Lifecycle"),
            cancellationToken: ct);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        // Pause active job -> wait for worker cancellation to persist Paused state.
        await service.PauseAsync(job.Id, ct);
        await pausedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        DownloadJob? paused = await _repository.GetJobByIdAsync(job.Id, ct);
        Assert.NotNull(paused);
        Assert.Equal(DownloadJobStatus.Paused, paused.Status);

        // Resume -> fails once -> Failed state persisted.
        await service.ResumeAsync(job.Id, ct);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        DownloadJob? failedJob = await _repository.GetJobByIdAsync(job.Id, ct);
        Assert.NotNull(failedJob);
        Assert.Equal(DownloadJobStatus.Failed, failedJob.Status);

        // Retry -> succeeds -> Completed state persisted.
        await service.RetryAsync(job.Id, ct);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        DownloadJob? doneJob = await _repository.GetJobByIdAsync(job.Id, ct);
        Assert.NotNull(doneJob);
        Assert.Equal(DownloadJobStatus.Completed, doneJob.Status);
        Assert.False(string.IsNullOrWhiteSpace(doneJob.OutputPath));
        Assert.True(Directory.Exists(doneJob.OutputPath));

        // CancelOrRemove with deleteCompletedOutputFiles = true deletes output and clears DB row.
        await service.CancelOrRemoveAsync(job.Id, deleteCompletedOutputFiles: true, ct);
        Assert.Null(await _repository.GetJobByIdAsync(job.Id, ct));
        Assert.False(Directory.Exists(doneJob.OutputPath));

        await service.ShutdownAsync();
    }

    [Fact]
    public async ValueTask GalleryDlToolManager_DownloadOrUpdate_RejectsInvalidPeAndSwapsValidPeAtomically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string exePath = Path.Combine(_tempDir, "gallery-dl-dltest.exe");
        byte[] badPayload = Encoding.UTF8.GetBytes("not-a-windows-executable");
        byte[] validPe = new byte[(1024 * 1024) + 64];
        validPe[0] = (byte)'M';
        validPe[1] = (byte)'Z';

        bool returnValid = false;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri?.AbsoluteUri == GalleryDlToolManager.LatestReleaseApiUrl)
            {
                const string json = """
                    {
                      "tag_name": "v1.31.0",
                      "assets": [
                        { "name": "gallery-dl.exe", "browser_download_url": "https://example.test/gallery-dl.exe" }
                      ]
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(returnValid ? validPe : badPayload)
            };
        }));

        using var manager = new GalleryDlToolManager(exePath, httpClient);

        // Corrupt/non-PE payload must fail and clean up any temp files.
        await Assert.ThrowsAsync<InvalidDataException>(() => manager.DownloadOrUpdateAsync(cancellationToken: ct));
        Assert.False(File.Exists(exePath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        // Valid PE payload swaps into place cleanly.
        returnValid = true;
        GalleryDlToolStatus status = await manager.DownloadOrUpdateAsync(cancellationToken: ct);
        Assert.True(File.Exists(exePath));
        Assert.Equal(GalleryDlInstallState.UpToDate, status.State);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    private sealed class FlakyFakeHandler(
        TaskCompletionSource started,
        bool blockFirstRun,
        bool failNextRun) : IDownloadSourceHandler
    {
        private int _attempt;

        public DownloadSourceKind SourceKind => DownloadSourceKind.Pixiv;

        public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.Pixiv;

        public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
            DownloadJob job,
            string stagingDirectory,
            DownloadExecutionCallbacks callbacks,
            CancellationToken cancellationToken = default)
        {
            int attempt = Interlocked.Increment(ref _attempt);
            if (attempt == 1 && blockFirstRun)
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            }

            if (attempt == 2 && failNextRun)
            {
                throw new InvalidOperationException("Simulated transient network failure.");
            }

            Directory.CreateDirectory(stagingDirectory);
            string filePath = Path.Combine(stagingDirectory, "p1.jpg");
            await File.WriteAllBytesAsync(filePath, [0xFF, 0xD8, 0xFF, 0xD9], cancellationToken).ConfigureAwait(false);

            return new DownloadSourceExecutionResult(
                [new DownloadStagedFile(filePath, "p1.jpg")],
                job.Title,
                "Artist",
                []);
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class OrderedFakeHandler(
        List<Guid> startedOrder,
        TaskCompletionSource firstStarted,
        TaskCompletionSource releaseFirst) : IDownloadSourceHandler
    {
        public DownloadSourceKind SourceKind => DownloadSourceKind.Pixiv;

        public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.Pixiv;

        public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
            DownloadJob job,
            string stagingDirectory,
            DownloadExecutionCallbacks callbacks,
            CancellationToken cancellationToken = default)
        {
            bool isFirst;
            lock (startedOrder)
            {
                isFirst = startedOrder.Count == 0;
                startedOrder.Add(job.Id);
            }

            if (isFirst)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            Directory.CreateDirectory(stagingDirectory);
            string filePath = Path.Combine(stagingDirectory, "p1.jpg");
            await File.WriteAllBytesAsync(filePath, [0xFF, 0xD8, 0xFF, 0xD9], cancellationToken).ConfigureAwait(false);

            return new DownloadSourceExecutionResult(
                [new DownloadStagedFile(filePath, "p1.jpg")],
                job.Title,
                "Artist",
                []);
        }
    }

    private sealed class FakeSourceHandler : IDownloadSourceHandler
    {
        public DownloadSourceKind SourceKind => DownloadSourceKind.Pixiv;

        public bool CanHandle(DownloadSourceKind sourceKind) => sourceKind == DownloadSourceKind.Pixiv;

        public async Task<DownloadSourceExecutionResult> DownloadToStagingAsync(
            DownloadJob job,
            string stagingDirectory,
            DownloadExecutionCallbacks callbacks,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(stagingDirectory);
            string filePath = Path.Combine(stagingDirectory, "page_00001_sample.jpg");
            await File.WriteAllBytesAsync(filePath, [0xFF, 0xD8, 0xFF, 0xD9], cancellationToken).ConfigureAwait(false);

            callbacks.OnMetadataResolved(new DownloadMetadataUpdate("Mock Artwork", "Mock Artist", ["TagA"], 1, "777888", null, "Pixiv", "Summary"));
            callbacks.OnProgress(new DownloadProgressUpdate(1, 1, 4, 4096));

            return new DownloadSourceExecutionResult(
                StagedFiles: [new DownloadStagedFile(filePath, "sample.jpg")],
                Title: "Mock Artwork",
                Artist: "Mock Artist",
                Tags: ["TagA"],
                ExternalItemId: "777888",
                SiteName: "Pixiv",
                Summary: "Summary");
        }
    }
}
