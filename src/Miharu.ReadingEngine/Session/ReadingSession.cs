using Miharu.Core.Models;
using Miharu.ReadingEngine.Layout;

namespace Miharu.ReadingEngine.Session;

/// <summary>
/// UI-agnostic state machine managing active chapter/page navigation, spread layout recomputation,
/// zoom/fit preferences, progress snapshots, and chapter boundary transitions.
/// </summary>
public sealed class ReadingSession
{
    private readonly ReadingSessionOptions _options;
    private PageDimensions[] _pageDimensions = [];

    /// <summary>
    /// Raised whenever reading progress changes due to navigation, chapter change, or preference updates affecting layout.
    /// </summary>
    public event EventHandler<ReadingProgress>? ProgressChanged;

    /// <summary>
    /// Initializes a new instance of <see cref="ReadingSession"/>.
    /// </summary>
    public ReadingSession(
        Series series,
        IReadOnlyList<Chapter> chapters,
        int initialChapterIndex = 0,
        int initialPageIndex = 0,
        int? initialChapterPageCount = null,
        IReadOnlyList<PageDimensions>? initialPageDimensions = null,
        ReadingSessionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(chapters);

        if (chapters.Count == 0)
        {
            throw new ArgumentException("A reading session requires at least one chapter.", nameof(chapters));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(initialChapterIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(initialChapterIndex, chapters.Count);

        var effectiveOptions = options ?? ReadingSessionOptions.Default;
        effectiveOptions.Validate();

        Series = series;
        Chapters = [.. chapters];
        _options = effectiveOptions;

        ReadingMode = effectiveOptions.ReadingMode;
        ReadingDirection = effectiveOptions.ReadingDirection;
        OffsetFirstPage = effectiveOptions.OffsetFirstPage;
        FitMode = effectiveOptions.FitMode;
        ZoomFactor = Math.Clamp(effectiveOptions.ZoomFactor, effectiveOptions.MinZoomFactor, effectiveOptions.MaxZoomFactor);
        ChapterTransitionMode = effectiveOptions.ChapterTransitionMode;

        ChapterIndex = initialChapterIndex;
        InitializeChapterState(initialChapterPageCount ?? CurrentChapter.PageCount, initialPageIndex, initialPageDimensions, anchorToLastSpread: false);
    }

    /// <summary>
    /// Gets the active series.
    /// </summary>
    public Series Series { get; }

    /// <summary>
    /// Gets the ordered list of chapters in this session.
    /// </summary>
    public IReadOnlyList<Chapter> Chapters { get; }

    /// <summary>
    /// Gets the zero-based index of the current chapter.
    /// </summary>
    public int ChapterIndex { get; private set; }

    /// <summary>
    /// Gets the currently active chapter.
    /// </summary>
    public Chapter CurrentChapter => Chapters[ChapterIndex];

    /// <summary>
    /// Gets the page count of the currently active chapter.
    /// </summary>
    public int CurrentChapterPageCount { get; private set; }

    /// <summary>
    /// Gets the zero-based current page index within the active chapter.
    /// </summary>
    public int PageIndex { get; private set; }

    /// <summary>
    /// Gets the zero-based current spread index within <see cref="CurrentLayout"/>.
    /// </summary>
    public int SpreadIndex { get; private set; }

    /// <summary>
    /// Gets the active spread layout for the current chapter.
    /// </summary>
    public SpreadLayout CurrentLayout { get; private set; } = SpreadLayout.Empty(ReadingMode.SinglePage, ReadingDirection.RightToLeft);

    /// <summary>
    /// Gets the currently displayed spread slot, or <c>null</c> if the current chapter has no pages.
    /// </summary>
    public SpreadSlot? CurrentSpread => CurrentLayout.GetSpread(SpreadIndex);

    /// <summary>
    /// Gets the active reading mode.
    /// </summary>
    public ReadingMode ReadingMode { get; private set; }

    /// <summary>
    /// Gets the active reading direction.
    /// </summary>
    public ReadingDirection ReadingDirection { get; private set; }

    /// <summary>
    /// Gets a value indicating whether page 0 is treated as a solo cover in double-page mode.
    /// </summary>
    public bool OffsetFirstPage { get; private set; }

    /// <summary>
    /// Gets the active viewport fit mode.
    /// </summary>
    public FitMode FitMode { get; private set; }

    /// <summary>
    /// Gets the active zoom multiplier clamped to session bounds.
    /// </summary>
    public double ZoomFactor { get; private set; }

    /// <summary>
    /// Gets the active chapter boundary transition mode.
    /// </summary>
    public ChapterTransitionMode ChapterTransitionMode { get; private set; }

    /// <summary>
    /// Gets the current high-level view state of the session.
    /// </summary>
    public SessionViewState ViewState { get; private set; } = SessionViewState.Reading;

    /// <summary>
    /// Gets the active interstitial metadata when <see cref="ViewState"/> is <see cref="SessionViewState.ShowingInterstitial"/>.
    /// </summary>
    public InterstitialState? ActiveInterstitial { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a chapter exists before the current chapter.
    /// </summary>
    public bool HasPreviousChapter => ChapterIndex > 0;

    /// <summary>
    /// Gets a value indicating whether a chapter exists after the current chapter.
    /// </summary>
    public bool HasNextChapter => ChapterIndex < Chapters.Count - 1;

    /// <summary>
    /// Gets a value indicating whether the last page of the current chapter is currently visible.
    /// </summary>
    public bool IsCurrentChapterCompleted =>
        CurrentChapterPageCount > 0 && CurrentSpread?.ContainsPage(CurrentChapterPageCount - 1) == true;

    /// <summary>
    /// Advances to the next spread, opens/confirms a forward interstitial, or transitions directly in seamless mode.
    /// </summary>
    public NavigationResult Next()
    {
        if (ViewState == SessionViewState.ShowingInterstitial)
        {
            return ActiveInterstitial!.Direction == InterstitialDirection.Forward
                ? ConfirmInterstitial()
                : DismissInterstitial();
        }

        if (CurrentLayout.SpreadCount > 0 && SpreadIndex < CurrentLayout.SpreadCount - 1)
        {
            SpreadIndex++;
            PageIndex = CurrentLayout.Spreads[SpreadIndex].PrimaryPageIndex;
            RaiseProgressChanged();
            return CreateResult(NavigationOutcome.Moved);
        }

        if (!HasNextChapter)
        {
            return CreateResult(NavigationOutcome.ReachedSeriesEnd);
        }

        var nextChapterIndex = ChapterIndex + 1;
        if (ChapterTransitionMode == ChapterTransitionMode.Interstitial)
        {
            ActiveInterstitial = new InterstitialState(
                CurrentChapter,
                Chapters[nextChapterIndex],
                nextChapterIndex,
                InterstitialDirection.Forward);
            ViewState = SessionViewState.ShowingInterstitial;
            return CreateResult(NavigationOutcome.OpenedInterstitial);
        }

        return TransitionToChapter(nextChapterIndex, initialPageIndex: 0, chapterPageCount: null, pageDimensions: null, anchorToLastSpread: false);
    }

    /// <summary>
    /// Moves to the previous spread, opens/confirms a backward interstitial, or transitions directly in seamless mode.
    /// </summary>
    public NavigationResult Previous()
    {
        if (ViewState == SessionViewState.ShowingInterstitial)
        {
            return ActiveInterstitial!.Direction == InterstitialDirection.Backward
                ? ConfirmInterstitial()
                : DismissInterstitial();
        }

        if (CurrentLayout.SpreadCount > 0 && SpreadIndex > 0)
        {
            SpreadIndex--;
            PageIndex = CurrentLayout.Spreads[SpreadIndex].PrimaryPageIndex;
            RaiseProgressChanged();
            return CreateResult(NavigationOutcome.Moved);
        }

        if (!HasPreviousChapter)
        {
            return CreateResult(NavigationOutcome.ReachedSeriesStart);
        }

        var previousChapterIndex = ChapterIndex - 1;
        if (ChapterTransitionMode == ChapterTransitionMode.Interstitial)
        {
            ActiveInterstitial = new InterstitialState(
                CurrentChapter,
                Chapters[previousChapterIndex],
                previousChapterIndex,
                InterstitialDirection.Backward);
            ViewState = SessionViewState.ShowingInterstitial;
            return CreateResult(NavigationOutcome.OpenedInterstitial);
        }

        return TransitionToChapter(previousChapterIndex, initialPageIndex: 0, chapterPageCount: null, pageDimensions: null, anchorToLastSpread: true);
    }

    /// <summary>
    /// Confirms the currently active chapter interstitial and transitions to its target chapter.
    /// </summary>
    public NavigationResult ConfirmInterstitial()
    {
        if (ViewState != SessionViewState.ShowingInterstitial || ActiveInterstitial is null)
        {
            return CreateResult(NavigationOutcome.NoOp);
        }

        var interstitial = ActiveInterstitial;
        var anchorToLastSpread = interstitial.Direction == InterstitialDirection.Backward;
        return TransitionToChapter(interstitial.TargetChapterIndex, initialPageIndex: 0, chapterPageCount: null, pageDimensions: null, anchorToLastSpread);
    }

    /// <summary>
    /// Dismisses the currently active chapter interstitial and stays on the current chapter.
    /// </summary>
    public NavigationResult DismissInterstitial()
    {
        if (ViewState != SessionViewState.ShowingInterstitial)
        {
            return CreateResult(NavigationOutcome.NoOp);
        }

        ActiveInterstitial = null;
        ViewState = SessionViewState.Reading;
        return CreateResult(NavigationOutcome.DismissedInterstitial);
    }

    /// <summary>
    /// Navigates directly to the specified page index (clamped to the current chapter bounds).
    /// </summary>
    public NavigationResult GoToPage(int pageIndex)
    {
        var dismissed = ClearInterstitialIfActive();

        if (CurrentChapterPageCount == 0)
        {
            return CreateResult(dismissed ? NavigationOutcome.DismissedInterstitial : NavigationOutcome.NoOp);
        }

        var clampedPage = Math.Clamp(pageIndex, 0, CurrentChapterPageCount - 1);
        var targetSpread = CurrentLayout.GetSpreadIndexForPage(clampedPage);
        var changed = clampedPage != PageIndex || targetSpread != SpreadIndex;

        PageIndex = clampedPage;
        SpreadIndex = targetSpread;

        if (!changed)
        {
            return CreateResult(dismissed ? NavigationOutcome.DismissedInterstitial : NavigationOutcome.NoOp);
        }

        RaiseProgressChanged();
        return CreateResult(NavigationOutcome.Moved);
    }

    /// <summary>
    /// Navigates directly to the specified spread index (clamped to the current layout bounds).
    /// </summary>
    public NavigationResult GoToSpread(int spreadIndex)
    {
        var dismissed = ClearInterstitialIfActive();

        if (CurrentLayout.SpreadCount == 0)
        {
            return CreateResult(dismissed ? NavigationOutcome.DismissedInterstitial : NavigationOutcome.NoOp);
        }

        var clampedSpread = Math.Clamp(spreadIndex, 0, CurrentLayout.SpreadCount - 1);
        var primaryPage = CurrentLayout.Spreads[clampedSpread].PrimaryPageIndex;
        var changed = clampedSpread != SpreadIndex || primaryPage != PageIndex;

        SpreadIndex = clampedSpread;
        PageIndex = primaryPage;

        if (!changed)
        {
            return CreateResult(dismissed ? NavigationOutcome.DismissedInterstitial : NavigationOutcome.NoOp);
        }

        RaiseProgressChanged();
        return CreateResult(NavigationOutcome.Moved);
    }

    /// <summary>
    /// Transitions to the chapter matching <paramref name="chapterId"/>.
    /// </summary>
    public NavigationResult GoToChapter(
        Guid chapterId,
        int initialPageIndex = 0,
        int? chapterPageCount = null,
        IReadOnlyList<PageDimensions>? pageDimensions = null)
    {
        var targetIndex = -1;
        for (var i = 0; i < Chapters.Count; i++)
        {
            if (Chapters[i].Id == chapterId)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            throw new ArgumentException($"Chapter '{chapterId}' does not belong to this reading session.", nameof(chapterId));
        }

        return TransitionToChapter(targetIndex, initialPageIndex, chapterPageCount, pageDimensions, anchorToLastSpread: false);
    }

    /// <summary>
    /// Updates the current chapter's known page count and optional dimensions, keeping <see cref="PageIndex"/> anchored.
    /// </summary>
    public void UpdateCurrentChapterPages(int pageCount, IReadOnlyList<PageDimensions>? pageDimensions = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);

        var previousPage = PageIndex;
        var previousCount = CurrentChapterPageCount;
        InitializeChapterState(pageCount, previousPage, pageDimensions, anchorToLastSpread: false);

        if (previousCount != CurrentChapterPageCount || previousPage != PageIndex)
        {
            RaiseProgressChanged();
        }
    }

    /// <summary>
    /// Updates known dimensions for a single page and recomputes <see cref="CurrentLayout"/> while preserving <see cref="PageIndex"/>.
    /// </summary>
    public void UpdatePageDimensions(int pageIndex, PageDimensions dimensions)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, CurrentChapterPageCount);

        if (_pageDimensions[pageIndex] == dimensions)
        {
            return;
        }

        _pageDimensions[pageIndex] = dimensions;
        RebuildLayoutPreservingPage();
    }

    /// <summary>
    /// Changes the active reading mode and recomputes <see cref="CurrentLayout"/> while preserving <see cref="PageIndex"/>.
    /// </summary>
    public void SetReadingMode(ReadingMode mode)
    {
        if (ReadingMode == mode)
        {
            return;
        }

        ReadingMode = mode;
        RebuildLayoutPreservingPage();
        RaiseProgressChanged();
    }

    /// <summary>
    /// Changes the active reading direction and recomputes <see cref="CurrentLayout"/> while preserving <see cref="PageIndex"/>.
    /// </summary>
    public void SetReadingDirection(ReadingDirection direction)
    {
        if (ReadingDirection == direction)
        {
            return;
        }

        ReadingDirection = direction;
        RebuildLayoutPreservingPage();
        RaiseProgressChanged();
    }

    /// <summary>
    /// Toggles cover offset handling for double-page mode and recomputes <see cref="CurrentLayout"/>.
    /// </summary>
    public void SetOffsetFirstPage(bool offsetFirstPage)
    {
        if (OffsetFirstPage == offsetFirstPage)
        {
            return;
        }

        OffsetFirstPage = offsetFirstPage;
        RebuildLayoutPreservingPage();
    }

    /// <summary>
    /// Changes the active viewport fit mode.
    /// </summary>
    public void SetFitMode(FitMode fitMode) => FitMode = fitMode;

    /// <summary>
    /// Updates the zoom multiplier, clamped to session min/max bounds.
    /// </summary>
    public void SetZoomFactor(double zoomFactor)
    {
        if (!double.IsFinite(zoomFactor) || zoomFactor <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(zoomFactor), zoomFactor, "Zoom factor must be finite and positive.");
        }

        ZoomFactor = Math.Clamp(zoomFactor, _options.MinZoomFactor, _options.MaxZoomFactor);
    }

    /// <summary>
    /// Changes how chapter boundary transitions are handled.
    /// </summary>
    public void SetChapterTransitionMode(ChapterTransitionMode mode)
    {
        ChapterTransitionMode = mode;
        if (mode == ChapterTransitionMode.Seamless)
        {
            ClearInterstitialIfActive();
        }
    }

    /// <summary>
    /// Creates an immutable <see cref="ReadingProgress"/> snapshot representing the current session state.
    /// </summary>
    public ReadingProgress CreateProgressSnapshot(DateTimeOffset? timestampUtc = null) =>
        new(
            ChapterId: CurrentChapter.Id,
            SeriesId: Series.Id,
            CurrentPageIndex: PageIndex,
            TotalPages: CurrentChapterPageCount,
            IsCompleted: IsCurrentChapterCompleted,
            ReadingMode: ReadingMode,
            ReadingDirection: ReadingDirection,
            LastReadAtUtc: timestampUtc ?? DateTimeOffset.UtcNow);

    private NavigationResult TransitionToChapter(
        int targetChapterIndex,
        int initialPageIndex,
        int? chapterPageCount,
        IReadOnlyList<PageDimensions>? pageDimensions,
        bool anchorToLastSpread)
    {
        ClearInterstitialIfActive();
        ChapterIndex = targetChapterIndex;
        InitializeChapterState(chapterPageCount ?? CurrentChapter.PageCount, initialPageIndex, pageDimensions, anchorToLastSpread);
        RaiseProgressChanged();
        return CreateResult(NavigationOutcome.ChangedChapter);
    }

    private void InitializeChapterState(
        int pageCount,
        int requestedPageIndex,
        IReadOnlyList<PageDimensions>? pageDimensions,
        bool anchorToLastSpread)
    {
        CurrentChapterPageCount = Math.Max(0, pageCount);
        _pageDimensions = CurrentChapterPageCount == 0 ? [] : new PageDimensions[CurrentChapterPageCount];

        if (pageDimensions is not null && _pageDimensions.Length > 0)
        {
            var copyCount = Math.Min(pageDimensions.Count, _pageDimensions.Length);
            for (var i = 0; i < copyCount; i++)
            {
                _pageDimensions[i] = pageDimensions[i];
            }
        }

        CurrentLayout = BuildCurrentLayout();

        if (CurrentChapterPageCount == 0)
        {
            PageIndex = 0;
            SpreadIndex = 0;
            return;
        }

        if (anchorToLastSpread)
        {
            SpreadIndex = CurrentLayout.SpreadCount - 1;
            PageIndex = CurrentLayout.Spreads[SpreadIndex].PrimaryPageIndex;
            return;
        }

        PageIndex = Math.Clamp(requestedPageIndex, 0, CurrentChapterPageCount - 1);
        SpreadIndex = CurrentLayout.GetSpreadIndexForPage(PageIndex);
    }

    private void RebuildLayoutPreservingPage()
    {
        CurrentLayout = BuildCurrentLayout();
        if (CurrentChapterPageCount == 0)
        {
            PageIndex = 0;
            SpreadIndex = 0;
            return;
        }

        PageIndex = Math.Clamp(PageIndex, 0, CurrentChapterPageCount - 1);
        SpreadIndex = CurrentLayout.GetSpreadIndexForPage(PageIndex);
    }

    private SpreadLayout BuildCurrentLayout() =>
        SpreadLayoutEngine.BuildLayout(
            CurrentChapterPageCount,
            ReadingMode,
            ReadingDirection,
            _pageDimensions,
            new SpreadLayoutOptions
            {
                OffsetFirstPage = OffsetFirstPage,
                WidePageAspectRatioThreshold = _options.WidePageAspectRatioThreshold
            });

    private bool ClearInterstitialIfActive()
    {
        if (ViewState != SessionViewState.ShowingInterstitial)
        {
            return false;
        }

        ActiveInterstitial = null;
        ViewState = SessionViewState.Reading;
        return true;
    }

    private NavigationResult CreateResult(NavigationOutcome outcome) =>
        new(outcome, ChapterIndex, PageIndex, SpreadIndex, ViewState);

    private void RaiseProgressChanged() => ProgressChanged?.Invoke(this, CreateProgressSnapshot());
}
