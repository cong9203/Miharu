using Miharu.Core.Models;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;

namespace Miharu.ReadingEngine.Tests;

public sealed class ReadingSessionTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static (Series Series, IReadOnlyList<Chapter> Chapters) CreateFixture(params int[] chapterPageCounts)
    {
        var rootId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var series = new Series(
            Id: seriesId,
            LibraryRootId: rootId,
            SourceType: SourceType.Local,
            ExternalId: "test-series",
            Title: "Test Series",
            SortTitle: "Test Series",
            Summary: null,
            Writer: null,
            Penciller: null,
            Tags: null,
            CoverPath: null,
            DominantColorHex: null,
            IsFavorite: false,
            PreferredReadingMode: null,
            PreferredReadingDirection: null,
            CreatedAtUtc: FixedTime,
            UpdatedAtUtc: FixedTime);

        var chapters = chapterPageCounts
            .Select((count, idx) => new Chapter(
                Id: Guid.NewGuid(),
                SeriesId: seriesId,
                SourceType: SourceType.Local,
                ExternalId: $"ch-{idx + 1}",
                Title: $"Chapter {idx + 1}",
                VolumeName: null,
                VolumeNumber: 1,
                ChapterNumber: idx + 1,
                SortKey: $"ch-{idx + 1:D3}",
                StorageType: ChapterStorageType.Archive,
                SourcePath: $"ch-{idx + 1}.cbz",
                PageCount: count,
                FileSizeBytes: 1024,
                FileModifiedAtUtc: FixedTime,
                Summary: null,
                Writer: null,
                Penciller: null,
                Tags: null,
                CreatedAtUtc: FixedTime,
                UpdatedAtUtc: FixedTime))
            .ToArray();

        return (series, chapters);
    }

    [Fact]
    public void InterstitialMode_ForwardAndBackwardTransitions_RespectConfirmAndDismiss()
    {
        var (series, chapters) = CreateFixture(2, 3);
        var session = new ReadingSession(series, chapters, options: new ReadingSessionOptions
        {
            ChapterTransitionMode = ChapterTransitionMode.Interstitial
        });

        Assert.Equal(NavigationOutcome.ReachedSeriesStart, session.Previous().Outcome);

        var move = session.Next();
        Assert.Equal(NavigationOutcome.Moved, move.Outcome);
        Assert.Equal(1, session.PageIndex);
        Assert.True(session.IsCurrentChapterCompleted);

        // Stepping past last page opens forward interstitial.
        var openForward = session.Next();
        Assert.Equal(NavigationOutcome.OpenedInterstitial, openForward.Outcome);
        Assert.Equal(SessionViewState.ShowingInterstitial, session.ViewState);
        Assert.Equal(InterstitialDirection.Forward, session.ActiveInterstitial!.Direction);
        Assert.Equal(1, session.ActiveInterstitial.TargetChapterIndex);

        // Previous dismisses forward interstitial back to chapter 0 last page.
        var dismiss = session.Previous();
        Assert.Equal(NavigationOutcome.DismissedInterstitial, dismiss.Outcome);
        Assert.Equal(SessionViewState.Reading, session.ViewState);
        Assert.Equal(0, session.ChapterIndex);
        Assert.Equal(1, session.PageIndex);

        // Open again and confirm with Next().
        Assert.Equal(NavigationOutcome.OpenedInterstitial, session.Next().Outcome);
        var enterNext = session.Next();
        Assert.Equal(NavigationOutcome.ChangedChapter, enterNext.Outcome);
        Assert.Equal(1, session.ChapterIndex);
        Assert.Equal(0, session.PageIndex);

        // Stepping before page 0 opens backward interstitial.
        var openBackward = session.Previous();
        Assert.Equal(NavigationOutcome.OpenedInterstitial, openBackward.Outcome);
        Assert.Equal(InterstitialDirection.Backward, session.ActiveInterstitial!.Direction);
        Assert.Equal(0, session.ActiveInterstitial.TargetChapterIndex);

        // Confirm backward interstitial -> lands on chapter 0 last page.
        var backChapter = session.ConfirmInterstitial();
        Assert.Equal(NavigationOutcome.ChangedChapter, backChapter.Outcome);
        Assert.Equal(0, session.ChapterIndex);
        Assert.Equal(1, session.PageIndex);
    }

    [Fact]
    public void SeamlessMode_CrossesChapterBoundariesDirectlyAndClampsSeriesEnds()
    {
        var (series, chapters) = CreateFixture(2, 2);
        var session = new ReadingSession(series, chapters, options: new ReadingSessionOptions
        {
            ChapterTransitionMode = ChapterTransitionMode.Seamless
        });

        Assert.Equal(NavigationOutcome.ReachedSeriesStart, session.Previous().Outcome);
        Assert.Equal(NavigationOutcome.Moved, session.Next().Outcome);

        var nextChapter = session.Next();
        Assert.Equal(NavigationOutcome.ChangedChapter, nextChapter.Outcome);
        Assert.Equal(1, session.ChapterIndex);
        Assert.Equal(0, session.PageIndex);

        Assert.Equal(NavigationOutcome.Moved, session.Next().Outcome);
        Assert.Equal(NavigationOutcome.ReachedSeriesEnd, session.Next().Outcome);

        // Go back to start of chapter 1, then step seamlessly into chapter 0 last page.
        Assert.Equal(NavigationOutcome.Moved, session.Previous().Outcome);
        var prevChapter = session.Previous();
        Assert.Equal(NavigationOutcome.ChangedChapter, prevChapter.Outcome);
        Assert.Equal(0, session.ChapterIndex);
        Assert.Equal(1, session.PageIndex);
    }

    [Fact]
    public void DoublePageSession_UpdatePageDimensions_RecomputesLayoutWhilePreservingPageIndex()
    {
        var (series, chapters) = CreateFixture(6);
        var session = new ReadingSession(series, chapters, options: new ReadingSessionOptions
        {
            ReadingMode = ReadingMode.DoublePage,
            ReadingDirection = ReadingDirection.RightToLeft,
            OffsetFirstPage = true
        });

        // Initially page 0 is cover, (1,2) spread 1, (3,4) spread 2, (5) spread 3.
        session.GoToPage(4);
        Assert.Equal(4, session.PageIndex);
        Assert.Equal(2, session.SpreadIndex);
        Assert.True(session.CurrentSpread!.IsPaired);

        // Mark page 3 as wide: (3) becomes solo spread 2, (4,5) becomes spread 3.
        session.UpdatePageDimensions(3, new PageDimensions(2000, 1400));

        Assert.Equal(4, session.PageIndex);
        Assert.Equal(3, session.SpreadIndex);
        Assert.Equal([4, 5], session.CurrentSpread!.LogicalPageIndices);
        Assert.Equal([5, 4], session.CurrentSpread.DisplayPageIndices);
        Assert.True(session.IsCurrentChapterCompleted);
    }

    [Fact]
    public void GoToChapter_AndProgressEvents_EmitAccurateSnapshots()
    {
        var (series, chapters) = CreateFixture(3, 5);
        var emitted = new List<ReadingProgress>();
        var session = new ReadingSession(series, chapters);
        session.ProgressChanged += (_, p) => emitted.Add(p);

        var result = session.GoToChapter(chapters[1].Id, initialPageIndex: 99);
        Assert.Equal(NavigationOutcome.ChangedChapter, result.Outcome);
        Assert.Equal(1, session.ChapterIndex);
        Assert.Equal(4, session.PageIndex);

        var snapshot = session.CreateProgressSnapshot(FixedTime);
        Assert.Equal(chapters[1].Id, snapshot.ChapterId);
        Assert.Equal(series.Id, snapshot.SeriesId);
        Assert.Equal(4, snapshot.CurrentPageIndex);
        Assert.Equal(5, snapshot.TotalPages);
        Assert.True(snapshot.IsCompleted);
        Assert.Equal(FixedTime, snapshot.LastReadAtUtc);
        Assert.Single(emitted);
    }

    [Fact]
    public void SetZoomFactor_ClampsToConfiguredBounds()
    {
        var (series, chapters) = CreateFixture(4);
        var session = new ReadingSession(series, chapters, options: new ReadingSessionOptions
        {
            MinZoomFactor = 0.5,
            MaxZoomFactor = 3.0,
            ZoomFactor = 1.0
        });

        session.SetZoomFactor(0.1);
        Assert.Equal(0.5, session.ZoomFactor);

        session.SetZoomFactor(10.0);
        Assert.Equal(3.0, session.ZoomFactor);
    }
}
