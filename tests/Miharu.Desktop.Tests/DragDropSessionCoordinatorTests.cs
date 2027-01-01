using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.Tests;

public sealed class DragDropSessionCoordinatorTests
{
    [Fact]
    public void ClassifyDragOver_MemoizesPerSession_UntilReset()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"miharu-dd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cbzPath = Path.Combine(tempDir, "chapter1.cbz");
        File.WriteAllBytes(cbzPath, [1, 2, 3]);

        try
        {
            var coordinator = new DragDropSessionCoordinator();
            int fileCalls = 0;
            int textCalls = 0;

            LaunchBatchClassification? first = null;
            for (int i = 0; i < 10; i++)
            {
                LaunchBatchClassification result = coordinator.ClassifyDragOver(
                    () =>
                    {
                        fileCalls++;
                        return [cbzPath];
                    },
                    () =>
                    {
                        textCalls++;
                        return "https://example.com/ignored";
                    });

                first ??= result;
                Assert.Same(first, result);
            }

            Assert.Equal(1, fileCalls);
            Assert.Equal(0, textCalls);
            Assert.True(coordinator.HasCachedClassification);
            Assert.True(first!.HasLocalTargets);

            coordinator.Reset();
            Assert.False(coordinator.HasCachedClassification);

            LaunchBatchClassification afterReset = coordinator.ClassifyDragOver(
                () =>
                {
                    fileCalls++;
                    return [cbzPath];
                },
                () => null);

            Assert.Equal(2, fileCalls);
            Assert.True(afterReset.HasLocalTargets);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ClassifyDragOver_FallsBackToTextUrl_WhenNoSupportedLocalFiles()
    {
        var coordinator = new DragDropSessionCoordinator();
        int textCalls = 0;

        LaunchBatchClassification result = coordinator.ClassifyDragOver(
            () => [@"C:\does-not-exist\notes.txt"],
            () =>
            {
                textCalls++;
                return "https://www.pixiv.net/artworks/123456";
            });

        Assert.Equal(1, textCalls);
        Assert.False(result.HasLocalTargets);
        Assert.True(result.HasUrls);
        Assert.Single(result.Urls);
    }

    [Fact]
    public void ResolveDrop_ClearsCache_AndClassifiesFreshPayload()
    {
        var coordinator = new DragDropSessionCoordinator();

        _ = coordinator.ClassifyDragOver(
            () => [@"C:\does-not-exist\ignored.bin"],
            () => null);
        Assert.True(coordinator.HasCachedClassification);

        LaunchBatchClassification dropped = coordinator.ResolveDrop(
            [],
            () => "https://mangadex.org/title/00000000-0000-0000-0000-000000000001");

        Assert.False(coordinator.HasCachedClassification);
        Assert.True(dropped.HasUrls);
        Assert.Single(dropped.Urls);
    }
}
