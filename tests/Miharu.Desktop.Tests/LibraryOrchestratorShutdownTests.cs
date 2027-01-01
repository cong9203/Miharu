using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.Tests;

public sealed class LibraryOrchestratorShutdownTests
{
    [Fact]
    public async ValueTask Dispose_DuringActiveScan_CancelsCleanlyWithoutObjectDisposedException()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"miharu-orch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "library.db");
        string rootDir = Path.Combine(tempDir, "root");
        Directory.CreateDirectory(rootDir);

        try
        {
            var factory = new SqliteConnectionFactory($"Data Source={dbPath};Pooling=False;Foreign Keys=True");
            var initializer = new SqliteDatabaseInitializer(factory);
            await initializer.InitializeAsync(TestContext.Current.CancellationToken);

            var repository = new SqliteLibraryRepository(factory);
            await repository.UpsertLibraryRootAsync(
                new LibraryRoot(
                    Id: Guid.NewGuid(),
                    "TestRoot",
                    rootDir,
                    SourceType.Local,
                    DateTimeOffset.UtcNow,
                    LastScannedAtUtc: null),
                TestContext.Current.CancellationToken);

            var scanner = new BlockingScanner();
            var coverSync = new CoverSyncService(repository, new NoOpCoverCacheService(), maxConcurrency: 1);
            var backup = new SqliteDatabaseBackupService(factory, initializer);
            var orchestrator = new LibraryOrchestrator(repository, scanner, coverSync, backup);

            Task scanTask = orchestrator.RescanAllAsync(TestContext.Current.CancellationToken);
            await scanner.EnteredScan.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Rapid dispose while scan holds _scanGate, plus idempotent second Dispose().
            orchestrator.Dispose();
            orchestrator.Dispose();

            await scanTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(scanner.WasCanceled);

            // Post-dispose RescanAllAsync returns cleanly without throwing ObjectDisposedException.
            await orchestrator.RescanAllAsync(TestContext.Current.CancellationToken);
            Assert.False(orchestrator.IsScanning);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class BlockingScanner : ILibraryScanner
    {
        public TaskCompletionSource EnteredScan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool WasCanceled { get; private set; }

        public async Task<ScanResult> ScanAsync(LibraryRoot root, CancellationToken cancellationToken = default)
        {
            EnteredScan.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                WasCanceled = true;
                throw;
            }

            return new ScanResult(root.Id, 0, 0, 0, 0, 0, 0, 0, TimeSpan.Zero, []);
        }

        public ComicInfoMetadata? ReadSeriesComicInfo(string seriesDirectoryPath) => null;
    }

    private sealed class NoOpCoverCacheService : ICoverCacheService
    {
        public string GetExpectedCoverPath(Guid seriesId) => Path.Combine(Path.GetTempPath(), $"{seriesId:N}.webp");

        public Task<CoverMetadataResult?> GenerateOrGetCoverAsync(
            Series series,
            string? seriesDirectoryPath,
            IReadOnlyList<Chapter> chapters,
            bool forceRegenerate = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<CoverMetadataResult?>(null);

        public Task<CoverMetadataResult> GenerateCoverFromStreamAsync(
            Guid seriesId,
            Stream imageStream,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new CoverMetadataResult(GetExpectedCoverPath(seriesId), "#3B82F6"));
    }
}
