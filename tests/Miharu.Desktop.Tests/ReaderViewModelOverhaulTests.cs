using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Desktop.ViewModels;
using Miharu.Infrastructure.Imaging;
using Miharu.ReadingEngine.Layout;

namespace Miharu.Desktop.Tests;

public sealed class ReaderViewModelOverhaulTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly SkiaPageDecoder _pageDecoder;

    public ReaderViewModelOverhaulTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"miharu-reader-vm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsService = new AppSettingsService(Path.Combine(_tempDir, AppSettingsService.SettingsFileName));
        _themeService = new ThemeService();
        _pageDecoder = new SkiaPageDecoder();
    }

    public void Dispose()
    {
        _settingsService.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async ValueTask TwoWayDirectionAndReadingModeSync_PreservesLastModeAndHorizontalDirection()
    {
        await using ReaderViewModel vm = CreateReaderViewModel("My Manga", "Chapter 1", SourceType.Local, "series-1", "ch-1");

        // Start in DoublePage + LeftToRight.
        vm.SetReadingModeCommand.Execute(ReadingMode.DoublePage);
        vm.SetReadingDirectionCommand.Execute(ReadingDirection.LeftToRight);
        Assert.True(vm.IsDoublePageMode);
        Assert.True(vm.IsLeftToRightDirection);
        Assert.False(vm.IsVerticalDirection);
        Assert.Equal("Double", vm.CurrentReadingModeLabel);

        // Selecting Vertical switches ReadingMode to Webtoon while remembering LTR & Double.
        vm.SetReadingDirectionCommand.Execute(ReadingDirection.TopToBottom);
        Assert.Equal(ReadingMode.Webtoon, vm.ReadingMode);
        Assert.True(vm.IsVerticalDirection);
        Assert.False(vm.IsLeftToRightDirection);
        Assert.False(vm.IsRightToLeftDirection);
        Assert.Equal("Webtoon", vm.CurrentReadingModeLabel);

        // Switching back to Single restores remembered LTR direction.
        vm.SetReadingModeCommand.Execute(ReadingMode.SinglePage);
        Assert.Equal(ReadingMode.SinglePage, vm.ReadingMode);
        Assert.Equal(ReadingDirection.LeftToRight, vm.ReadingDirection);
        Assert.True(vm.IsLeftToRightDirection);

        // Switching to Double -> Webtoon -> selecting RightToLeft restores Double with RTL.
        vm.SetReadingModeCommand.Execute(ReadingMode.DoublePage);
        vm.SetReadingModeCommand.Execute(ReadingMode.Webtoon);
        Assert.True(vm.IsVerticalDirection);

        vm.SetReadingDirectionCommand.Execute(ReadingDirection.RightToLeft);
        Assert.Equal(ReadingMode.DoublePage, vm.ReadingMode);
        Assert.Equal(ReadingDirection.RightToLeft, vm.ReadingDirection);
        Assert.True(vm.IsRightToLeftDirection);
    }

    [Fact]
    public async ValueTask TopHudTitle_DeduplicatesIdenticalLocalTitles_AndSwapsPixivArtworkAboveArtist()
    {
        await using (ReaderViewModel multiChapter = CreateReaderViewModel("Frieren", "Chapter 12", SourceType.Local, "s1", "c1"))
        {
            Assert.Equal("Chapter 12", multiChapter.PrimaryHudTitle);
            Assert.Equal("Frieren", multiChapter.SecondaryHudTitle);
            Assert.True(multiChapter.HasSecondaryHudTitle);
        }

        await using (ReaderViewModel adHoc = CreateReaderViewModel("OneShot.cbz", "OneShot.cbz", SourceType.Local, "adhoc:x", "adhoc:x"))
        {
            Assert.Equal("OneShot.cbz", adHoc.PrimaryHudTitle);
            Assert.Equal(string.Empty, adHoc.SecondaryHudTitle);
            Assert.False(adHoc.HasSecondaryHudTitle);
        }

        await using (ReaderViewModel pixiv = CreateReaderViewModel("Sunset Over Kyoto", "Artist Name", SourceType.Online, "pixiv:12345", "pixiv:12345:p"))
        {
            Assert.Equal("Sunset Over Kyoto", pixiv.PrimaryHudTitle);
            Assert.Equal("Artist Name", pixiv.SecondaryHudTitle);
            Assert.True(pixiv.HasSecondaryHudTitle);
        }
    }

    [Fact]
    public async ValueTask TopHudPopupsFitZoomAndIcons_CoordinateCleanly()
    {
        await using ReaderViewModel vm = CreateReaderViewModel("Series", "Ch. 1", SourceType.Local, "s2", "c2");

        Assert.Equal(MiharuIconKind.CornersOut, vm.FullscreenIcon);
        vm.SyncFullscreenState(true);
        Assert.Equal(MiharuIconKind.CornersIn, vm.FullscreenIcon);

        // Zoom cluster commands.
        vm.ZoomInCommand.Execute(null);
        Assert.True(vm.ZoomFactor > 1.1);
        vm.ZoomOutCommand.Execute(null);
        Assert.InRange(vm.ZoomFactor, 0.99, 1.01);
        vm.ZoomInCommand.Execute(null);
        vm.ResetZoomCommand.Execute(null);
        Assert.Equal("100%", vm.ZoomPercentText);

        // Fit Mode Original selection.
        vm.SelectFitModeFromMenuCommand.Execute(FitMode.Original);
        Assert.Equal(FitMode.Original, vm.FitMode);
        Assert.True(vm.IsFitOriginal);
        Assert.Equal("Original", vm.CurrentFitModeLabel);
        Assert.Equal(MiharuIconKind.File, vm.CurrentFitModeIcon);

        // Mutual exclusion across Mode popup, Fit popup, and Settings drawer.
        vm.ToggleModePopupCommand.Execute(null);
        Assert.True(vm.IsModePopupOpen);
        Assert.True(vm.IsAnyTopMenuOpen);

        vm.ToggleFitPopupCommand.Execute(null);
        Assert.False(vm.IsModePopupOpen);
        Assert.True(vm.IsFitPopupOpen);

        vm.ToggleSettingsCommand.Execute(null);
        Assert.False(vm.IsFitPopupOpen);
        Assert.True(vm.IsSettingsOpen);

        // HideHud is blocked while Settings drawer or top menu is open.
        vm.HideHud();
        Assert.True(vm.IsHudVisible);

        // Closing Settings and opening Mode popup: ToggleHud closes popup first.
        vm.CloseSettingsCommand.Execute(null);
        vm.ToggleModePopupCommand.Execute(null);
        vm.ToggleHudCommand.Execute(null);
        Assert.False(vm.IsModePopupOpen);
        Assert.True(vm.IsHudVisible);

        // Next ToggleHud hides HUD.
        vm.ToggleHudCommand.Execute(null);
        Assert.False(vm.IsHudVisible);
    }

    [Fact]
    public async ValueTask PageTransitionMode_CommandSwitchesStateCleanly()
    {
        await using ReaderViewModel vm = CreateReaderViewModel("Series", "Ch. 1", SourceType.Local, "s3", "c3");

        Assert.Equal(PageTransitionMode.Default, vm.PageTransitionMode);
        Assert.True(vm.IsDefaultPageTransition);
        Assert.False(vm.IsSmoothPageTransition);

        vm.SetPageTransitionModeCommand.Execute(PageTransitionMode.Smooth);
        Assert.Equal(PageTransitionMode.Smooth, vm.PageTransitionMode);
        Assert.True(vm.IsSmoothPageTransition);
        Assert.False(vm.IsDefaultPageTransition);
    }

    private ReaderViewModel CreateReaderViewModel(
        string seriesTitle,
        string chapterTitle,
        SourceType sourceType,
        string seriesExternalId,
        string chapterExternalId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var series = new Series(
            Id: Guid.NewGuid(),
            LibraryRootId: Guid.Empty,
            SourceType: sourceType,
            ExternalId: seriesExternalId,
            Title: seriesTitle,
            SortTitle: seriesTitle,
            Author: null,
            Tags: null,
            CoverPath: null,
            DominantColorHex: null,
            IsFavorite: false,
            PreferredReadingMode: null,
            PreferredReadingDirection: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now);

        var chapter = new Chapter(
            Id: Guid.NewGuid(),
            SeriesId: series.Id,
            SourceType: sourceType,
            ExternalId: chapterExternalId,
            Title: chapterTitle,
            VolumeName: null,
            VolumeNumber: null,
            ChapterNumber: null,
            SortKey: "0001",
            StorageType: ChapterStorageType.Directory,
            SourcePath: _tempDir,
            PageCount: 0,
            FileSizeBytes: 0,
            FileModifiedAtUtc: now,
            Summary: null,
            Writer: null,
            Penciller: null,
            Tags: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now);

        return new ReaderViewModel(
            series: series,
            chapters: [chapter],
            initialChapter: chapter,
            initialPageIndex: 0,
            existingProgress: null,
            mangaSource: new EmptyMangaSource(sourceType),
            pageDecoder: _pageDecoder,
            saveProgressAsync: null,
            themeService: _themeService,
            settingsService: _settingsService,
            onExitRequested: static () => Task.CompletedTask,
            onFullscreenRequested: static _ => { });
    }

    private sealed class EmptyMangaSource(SourceType sourceType) : IMangaSource
    {
        public SourceType SourceType { get; } = sourceType;
        public string Name => "TestEmpty";
        public IPageProvider CreatePageProvider(Chapter chapter) => new EmptyPageProvider();
    }

    private sealed class EmptyPageProvider : IPageProvider
    {
        public Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PageEntry>>([]);

        public Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default) =>
            Task.FromException<Stream>(new NotSupportedException());
    }
}
