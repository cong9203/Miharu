using Miharu.Core.Downloads;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.Tests;

public sealed class AppToastServiceTests
{
    private static DownloadJob CreateJob(string title, string? outputPath = @"C:\Downloads\Sample") =>
        new(
            Id: Guid.NewGuid(),
            SourceKind: DownloadSourceKind.MangaDex,
            SourceUrl: $"https://mangadex.org/chapter/{Guid.NewGuid():N}",
            Title: title,
            Artist: null,
            Tags: [],
            ThumbnailPath: null,
            WorkingDirectory: @"C:\Staging",
            OutputPath: outputPath,
            Status: DownloadJobStatus.Completed,
            TotalPages: 10,
            CompletedPages: 10,
            DownloadedBytes: 1024,
            ErrorMessage: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            CompletedAtUtc: DateTimeOffset.UtcNow);

    [Fact]
    public void SingleCompletion_ShowsOpenFolderAction_AndInvokesFolderHandler()
    {
        string? openedPath = null;
        int navigated = 0;

        using var service = new AppToastService(
            queueService: null,
            dispatchToUi: static action => action(),
            autoDismissDelay: TimeSpan.FromMinutes(1),
            openFolderAction: path => openedPath = path);
        service.AttachNavigateToDownloader(() => navigated++);

        service.NotifyJobCompleted(CreateJob("Chapter 1", @"C:\Downloads\Ch1.cbz"));

        Assert.True(service.IsVisible);
        Assert.False(service.IsError);
        Assert.Equal("Download Complete", service.Title);
        Assert.Equal("Chapter 1", service.Message);
        Assert.Equal("Open Folder", service.ActionLabel);
        Assert.Equal(1, service.CoalescedCount);

        service.InvokeAction();

        Assert.False(service.IsVisible);
        Assert.Equal(@"C:\Downloads\Ch1.cbz", openedPath);
        Assert.Equal(0, navigated);
    }

    [Fact]
    public void RapidMultiCompletion_CoalescesIntoSummaryToast_AndNavigatesToQueue()
    {
        string? openedPath = null;
        int navigated = 0;

        using var service = new AppToastService(
            queueService: null,
            dispatchToUi: static action => action(),
            autoDismissDelay: TimeSpan.FromMinutes(1),
            openFolderAction: path => openedPath = path);
        service.AttachNavigateToDownloader(() => navigated++);

        service.NotifyJobCompleted(CreateJob("Ch 1"));
        service.NotifyJobCompleted(CreateJob("Ch 2"));
        service.NotifyJobCompleted(CreateJob("Ch 3"));

        Assert.True(service.IsVisible);
        Assert.Equal("Downloads Complete", service.Title);
        Assert.Equal("Downloaded 3 items", service.Message);
        Assert.Equal("View Queue", service.ActionLabel);
        Assert.Equal(3, service.CoalescedCount);

        service.InvokeAction();

        Assert.Null(openedPath);
        Assert.Equal(1, navigated);
    }

    [Fact]
    public void FailureAfterCompletion_ResetsCategoryAndClearsStaleOpenFolderPath()
    {
        string? openedPath = null;
        int navigated = 0;

        using var service = new AppToastService(
            queueService: null,
            dispatchToUi: static action => action(),
            autoDismissDelay: TimeSpan.FromMinutes(1),
            openFolderAction: path => openedPath = path);
        service.AttachNavigateToDownloader(() => navigated++);

        service.NotifyJobCompleted(CreateJob("Completed One", @"C:\Downloads\Old.cbz"));
        service.NotifyJobFailed(CreateJob("Broken Chapter", outputPath: null));

        Assert.True(service.IsVisible);
        Assert.True(service.IsError);
        Assert.Equal("Download Failed", service.Title);
        Assert.Equal("Broken Chapter", service.Message);
        Assert.Equal("View Queue", service.ActionLabel);
        Assert.Equal(1, service.CoalescedCount);

        service.InvokeAction();

        Assert.Null(openedPath);
        Assert.Equal(1, navigated);
    }

    [Fact]
    public async ValueTask HoverPausesAutoDismiss_AndLeaveResumesDismiss()
    {
        using var service = new AppToastService(
            queueService: null,
            dispatchToUi: static action => action(),
            autoDismissDelay: TimeSpan.FromMilliseconds(120),
            hoverResumeDelay: TimeSpan.FromMilliseconds(80));

        service.NotifyJobCompleted(CreateJob("Hovered Item"));
        service.SetPointerHovered(true);

        await Task.Delay(220, TestContext.Current.CancellationToken);
        Assert.True(service.IsVisible);

        service.SetPointerHovered(false);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(service.IsVisible);
    }
}
