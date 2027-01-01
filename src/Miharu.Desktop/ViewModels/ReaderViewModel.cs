using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Imaging;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.ReadingEngine.Caching;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;
using SkiaSharp;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Full-featured ViewModel for the Immersive SkiaSharp Reader: wires <see cref="ReadingSession"/>,
/// <see cref="PageCacheCoordinator{TPage}"/>, off-thread <see cref="SkiaPageDecoder"/>,
/// debounced SQLite progress persistence, and the auto-hiding Floating Glass HUD.
/// </summary>
public sealed partial class ReaderViewModel : ObservableObject, IAsyncDisposable
{
    private const int MaxDecodedPageWidth = 4096;
    private const int MaxDecodedPageHeight = 16384;
    private const int MaxThumbnailWidth = 240;
    private const int MaxThumbnailHeight = 160;
    private const int OnlineThumbnailDebounceMs = 120;
    private const int ProgressDebounceMs = 600;
    private const int ItemSettingsDebounceMs = 350;

    private readonly IMangaSource _mangaSource;
    private readonly SkiaPageDecoder _pageDecoder;
    private readonly Func<ReadingProgress, CancellationToken, Task>? _saveProgressAsync;
    private readonly ReaderItemSourceKind? _persistenceSourceKind;
    private readonly string? _persistenceItemKey;
    private readonly Func<ReaderItemSettings, CancellationToken, Task>? _saveItemSettingsAsync;
    private readonly LastReadSourceType? _lastReadSourceType;
    private readonly string? _lastReadItemKey;
    private readonly Func<LastReadState, CancellationToken, Task>? _saveLastReadStateAsync;
    private readonly ThemeService _themeService;
    private readonly AppSettingsService _settingsService;
    private readonly Func<Task> _onExitRequested;
    private readonly Action<bool> _onFullscreenRequested;
    private readonly bool _isOnlinePixivStream;
    private readonly bool _isPixivArtworkTitleOrder;

    private int? _forwardPreloadNextPages;
    private ReadingMode _lastNonWebtoonMode;
    private ReadingDirection _lastHorizontalDirection;

    private readonly ReadingSession _session;
    private readonly PageCacheCoordinator<DecodedPage> _cacheCoordinator;
    private readonly ReaderThumbnailCache _thumbnailCache;
    private readonly SemaphoreSlim _localThumbnailGate = new(2, 2);
    private readonly SemaphoreSlim _onlineThumbnailGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, Lazy<Task<ChapterPageContext>>> _chapterContexts = new();
    private readonly Dictionary<Guid, Chapter> _chaptersById;
    private readonly Dictionary<int, PageLease<DecodedPage>> _activeLeases = [];

    private Guid _thumbnailChapterId;

    private PageDimensions[] _currentChapterDimensions = [];
    private CancellationTokenSource? _activeLoadCts;
    private CancellationTokenSource? _progressDebounceCts;
    private CancellationTokenSource? _itemSettingsDebounceCts;
    private CancellationTokenSource? _lastReadDebounceCts;
    private ReadingProgress? _pendingProgress;
    private ReaderItemSettings? _pendingItemSettings;
    private LastReadState? _pendingLastReadState;
    private bool _isSyncingScrubber;
    private bool _isSyncingChapterPicker;
    private bool _isInitializingSettings = true;
    private int _isSwitchingChapter;
    private bool _closed;

    [ObservableProperty]
    private string _seriesTitle;

    [ObservableProperty]
    private string _chapterTitle = string.Empty;

    [ObservableProperty]
    private int _currentPageNumber = 1;

    [ObservableProperty]
    private int _totalPages = 1;

    [ObservableProperty]
    private double _scrubberPageNumber = 1.0;

    [ObservableProperty]
    private string _pageReadout = "1 / 1";

    [ObservableProperty]
    private bool _hasPreviousChapter;

    [ObservableProperty]
    private bool _hasNextChapter;

    [ObservableProperty]
    private ReadingMode _readingMode;

    [ObservableProperty]
    private ReadingDirection _readingDirection;

    [ObservableProperty]
    private bool _offsetFirstPage;

    [ObservableProperty]
    private FitMode _fitMode;

    [ObservableProperty]
    private ReaderBackgroundTone _backgroundTone = ReaderBackgroundTone.Dark;

    [ObservableProperty]
    private double _zoomFactor = 1.0;

    [ObservableProperty]
    private bool _isHudVisible = true;

    [ObservableProperty]
    private bool _isHudAutoHideEnabled = true;

    [ObservableProperty]
    private bool _isSettingsOpen;

    [ObservableProperty]
    private bool _isModePopupOpen;

    [ObservableProperty]
    private bool _isFitPopupOpen;

    [ObservableProperty]
    private PageTransitionMode _pageTransitionMode;

    [ObservableProperty]
    private bool _isThumbnailStripOpen;

    [ObservableProperty]
    private bool _isFullscreen;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private bool _isLoadingChapter = true;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isShowingInterstitial;

    [ObservableProperty]
    private string _interstitialHeadline = string.Empty;

    [ObservableProperty]
    private string _interstitialSubtext = string.Empty;

    [ObservableProperty]
    private Chapter? _selectedChapter;

    [ObservableProperty]
    private int _selectedSettingsTabIndex;

    [ObservableProperty]
    private bool _autoCropWhiteMargins;

    // Color Filter state (real-time GPU SKColorFilter.CreateColorMatrix)
    [ObservableProperty]
    private bool _isGrayscaleFilter;

    [ObservableProperty]
    private double _brightnessFilter;

    [ObservableProperty]
    private double _saturationFilter;

    [ObservableProperty]
    private double _contrastFilter;

    [ObservableProperty]
    private double _sepiaFilter;

    [ObservableProperty]
    private double _hueFilter;

    private float[]? _colorFilterMatrix;

    public ReaderViewModel(
        Series series,
        IReadOnlyList<Chapter> chapters,
        Chapter initialChapter,
        int initialPageIndex,
        ReadingProgress? existingProgress,
        IMangaSource mangaSource,
        SkiaPageDecoder pageDecoder,
        LibraryOrchestrator? orchestrator,
        ThemeService themeService,
        AppSettingsService settingsService,
        Func<Task> onExitRequested,
        Action<bool> onFullscreenRequested,
        int? forwardPreloadNextPages = null,
        ReaderItemSettings? initialItemSettings = null,
        ReaderItemSourceKind? persistenceSourceKind = null,
        string? persistenceItemKey = null,
        Func<ReaderItemSettings, CancellationToken, Task>? saveItemSettingsAsync = null,
        LastReadSourceType? lastReadSourceType = null,
        string? lastReadItemKey = null,
        Func<LastReadState, CancellationToken, Task>? saveLastReadStateAsync = null)
        : this(
            series,
            chapters,
            initialChapter,
            initialPageIndex,
            existingProgress,
            mangaSource,
            pageDecoder,
            orchestrator is null ? null : orchestrator.SaveReadingProgressAsync,
            themeService,
            settingsService,
            onExitRequested,
            onFullscreenRequested,
            forwardPreloadNextPages,
            initialItemSettings,
            persistenceSourceKind,
            persistenceItemKey,
            saveItemSettingsAsync,
            lastReadSourceType,
            lastReadItemKey,
            saveLastReadStateAsync)
    {
    }

    public ReaderViewModel(
        Series series,
        IReadOnlyList<Chapter> chapters,
        Chapter initialChapter,
        int initialPageIndex,
        ReadingProgress? existingProgress,
        IMangaSource mangaSource,
        SkiaPageDecoder pageDecoder,
        Func<ReadingProgress, CancellationToken, Task>? saveProgressAsync,
        ThemeService themeService,
        AppSettingsService settingsService,
        Func<Task> onExitRequested,
        Action<bool> onFullscreenRequested,
        int? forwardPreloadNextPages = null,
        ReaderItemSettings? initialItemSettings = null,
        ReaderItemSourceKind? persistenceSourceKind = null,
        string? persistenceItemKey = null,
        Func<ReaderItemSettings, CancellationToken, Task>? saveItemSettingsAsync = null,
        LastReadSourceType? lastReadSourceType = null,
        string? lastReadItemKey = null,
        Func<LastReadState, CancellationToken, Task>? saveLastReadStateAsync = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(initialChapter);
        ArgumentNullException.ThrowIfNull(mangaSource);
        ArgumentNullException.ThrowIfNull(pageDecoder);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(onExitRequested);
        ArgumentNullException.ThrowIfNull(onFullscreenRequested);

        Series = series;
        Chapters = chapters;
        _chaptersById = chapters.ToDictionary(static c => c.Id);
        _mangaSource = mangaSource;
        _pageDecoder = pageDecoder;
        _saveProgressAsync = saveProgressAsync;
        _persistenceSourceKind = persistenceSourceKind;
        _persistenceItemKey = persistenceItemKey;
        _saveItemSettingsAsync = saveItemSettingsAsync;
        _lastReadSourceType = lastReadSourceType;
        _lastReadItemKey = lastReadItemKey;
        _saveLastReadStateAsync = saveLastReadStateAsync;
        _themeService = themeService;
        _settingsService = settingsService;
        _onExitRequested = onExitRequested;
        _onFullscreenRequested = onFullscreenRequested;
        _isOnlinePixivStream = series.SourceType == SourceType.Online;
        _isPixivArtworkTitleOrder =
            series.SourceType == SourceType.Online &&
            ((series.ExternalId?.StartsWith("pixiv:", StringComparison.OrdinalIgnoreCase) ?? false) ||
             (initialChapter.ExternalId?.StartsWith("pixiv:", StringComparison.OrdinalIgnoreCase) ?? false));
        _forwardPreloadNextPages = forwardPreloadNextPages.HasValue
            ? PixivPreloadWindowCalculator.ClampPreloadCount(forwardPreloadNextPages.Value)
            : null;

        AppSettings settings = _settingsService.Current;
        ReaderItemSettings? cleanItemSettings = initialItemSettings?.Sanitize();

        int initialChapterIndex = 0;
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].Id == initialChapter.Id)
            {
                initialChapterIndex = i;
                break;
            }
        }

        ReadingMode initialMode = cleanItemSettings?.ReadingMode
            ?? existingProgress?.ReadingMode
            ?? series.PreferredReadingMode
            ?? settings.DefaultReadingMode;

        ReadingDirection initialDirection = cleanItemSettings?.ReadingDirection
            ?? existingProgress?.ReadingDirection
            ?? series.PreferredReadingDirection
            ?? settings.DefaultReadingDirection;

        if (initialDirection == ReadingDirection.TopToBottom)
        {
            initialDirection = ReadingDirection.RightToLeft;
        }

        FitMode initialFitMode = cleanItemSettings is not null
            ? ToLayoutFitMode(cleanItemSettings.FitMode)
            : initialMode == ReadingMode.Webtoon
                ? FitMode.FitWidth
                : settings.DefaultFitMode;

        bool initialOffsetFirstPage = cleanItemSettings?.OffsetFirstPage ?? settings.DefaultOffsetFirstPage;
        bool initialAutoCrop = cleanItemSettings?.AutoCropWhiteMargins ?? settings.DefaultAutoCropWhiteMargins;
        PageTransitionMode initialPageTransition = cleanItemSettings?.PageTransition ?? settings.DefaultPageTransition;
        ReaderColorFilterSettings initialColor = cleanItemSettings?.ColorFilter ?? ReaderColorFilterSettings.Default;

        _lastNonWebtoonMode = initialMode != ReadingMode.Webtoon ? initialMode : ReadingMode.SinglePage;
        _lastHorizontalDirection = initialDirection;

        var sessionOptions = new ReadingSessionOptions
        {
            ReadingMode = initialMode,
            ReadingDirection = initialDirection,
            OffsetFirstPage = initialOffsetFirstPage,
            FitMode = initialFitMode,
            ZoomFactor = 1.0,
            MinZoomFactor = 0.5,
            MaxZoomFactor = 4.0,
            ChapterTransitionMode = settings.DefaultChapterTransition
        };

        _session = new ReadingSession(
            series,
            chapters,
            initialChapterIndex,
            initialPageIndex,
            options: sessionOptions);

        long cacheBudgetBytes = Math.Max(128, settings.ReaderRamCacheLimitMb) * 1024L * 1024L;
        int maxCachedPages = _forwardPreloadNextPages.HasValue
            ? Math.Max(12, _forwardPreloadNextPages.Value + 6)
            : 12;

        _cacheCoordinator = new PageCacheCoordinator<DecodedPage>(
            LoadPageOffThreadAsync,
            new PageCacheOptions
            {
                MaxCachedPages = maxCachedPages,
                MaxMemoryBytes = cacheBudgetBytes,
                MaxConcurrentLoads = 3,
                PreloadRadius = _forwardPreloadNextPages ?? 2
            });

        _seriesTitle = series.Title;
        _readingMode = _session.ReadingMode;
        _readingDirection = _session.ReadingDirection;
        _offsetFirstPage = _session.OffsetFirstPage;
        _fitMode = _session.FitMode;
        _backgroundTone = settings.DefaultReaderBackground;
        _isHudAutoHideEnabled = settings.IsHudAutoHideEnabled;
        _zoomFactor = _session.ZoomFactor;
        _isGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        _autoCropWhiteMargins = initialAutoCrop;
        _pageTransitionMode = initialPageTransition;
        _isGrayscaleFilter = initialColor.IsGrayscale;
        _brightnessFilter = initialColor.Brightness;
        _saturationFilter = initialColor.Saturation;
        _contrastFilter = initialColor.Contrast;
        _sepiaFilter = initialColor.Sepia;
        _hueFilter = initialColor.Hue;
        _colorFilterMatrix = ColorFilterMatrixBuilder.BuildMatrix(initialColor);
        _isInitializingSettings = false;

        _thumbnailCache = new ReaderThumbnailCache(
            disposeBitmap: static disposable =>
            {
                if (Dispatcher.UIThread.CheckAccess())
                {
                    disposable.Dispose();
                }
                else
                {
                    Dispatcher.UIThread.Post(disposable.Dispose, DispatcherPriority.Background);
                }
            });

        _session.ProgressChanged += OnSessionProgressChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        SyncSessionProperties();
        QueueLastReadStateSave();
        _ = LoadActiveChapterAsync(scrollWebtoonToCurrent: true);
    }

    public Series Series { get; }

    public IReadOnlyList<Chapter> Chapters { get; }

    public ObservableCollection<ReaderThumbnailItemViewModel> Thumbnails { get; } = [];

    public SpreadSlot? CurrentSpread => _session.CurrentSpread;

    public bool IsRightToLeft => ReadingDirection == ReadingDirection.RightToLeft;

    public bool IsSinglePageMode => ReadingMode == ReadingMode.SinglePage;

    public bool IsDoublePageMode => ReadingMode == ReadingMode.DoublePage;

    public bool IsWebtoonMode => ReadingMode == ReadingMode.Webtoon;

    public bool IsLeftToRight => ReadingDirection == ReadingDirection.LeftToRight;

    public bool IsLeftToRightDirection => ReadingMode != ReadingMode.Webtoon && ReadingDirection == ReadingDirection.LeftToRight;

    public bool IsRightToLeftDirection => ReadingMode != ReadingMode.Webtoon && ReadingDirection == ReadingDirection.RightToLeft;

    public bool IsVerticalDirection => ReadingMode == ReadingMode.Webtoon;

    public bool IsDefaultPageTransition => PageTransitionMode == PageTransitionMode.Default;

    public bool IsSmoothPageTransition => PageTransitionMode == PageTransitionMode.Smooth;

    public bool IsAnyTopMenuOpen => IsModePopupOpen || IsFitPopupOpen;

    public string CurrentReadingModeLabel => ReadingMode switch
    {
        ReadingMode.DoublePage => "Double",
        ReadingMode.Webtoon => "Webtoon",
        _ => "Single"
    };

    public MiharuIconKind CurrentReadingModeIcon => ReadingMode switch
    {
        ReadingMode.DoublePage => MiharuIconKind.Columns,
        ReadingMode.Webtoon => MiharuIconKind.Rows,
        _ => MiharuIconKind.BookOpenText
    };

    public string CurrentFitModeLabel => FitMode switch
    {
        FitMode.FitWidth => "Width",
        FitMode.FitPage => "Page",
        FitMode.Original => "Original",
        _ => "Height"
    };

    public MiharuIconKind CurrentFitModeIcon => FitMode switch
    {
        FitMode.FitWidth => MiharuIconKind.ArrowsOutLineHorizontal,
        FitMode.FitPage => MiharuIconKind.FrameCorners,
        FitMode.Original => MiharuIconKind.File,
        _ => MiharuIconKind.ArrowsOutLineVertical
    };

    public string PrimaryHudTitle
    {
        get
        {
            string primary = _isPixivArtworkTitleOrder ? SeriesTitle : ChapterTitle;
            string secondary = _isPixivArtworkTitleOrder ? ChapterTitle : SeriesTitle;
            return !string.IsNullOrWhiteSpace(primary) ? primary : secondary;
        }
    }

    public string SecondaryHudTitle
    {
        get
        {
            string primary = _isPixivArtworkTitleOrder ? SeriesTitle : ChapterTitle;
            string secondary = _isPixivArtworkTitleOrder ? ChapterTitle : SeriesTitle;
            if (string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
            {
                return string.Empty;
            }

            return string.Equals(primary.Trim(), secondary.Trim(), StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : secondary;
        }
    }

    public bool HasSecondaryHudTitle => !string.IsNullOrEmpty(SecondaryHudTitle);

    public bool IsFitHeight => FitMode == FitMode.FitHeight;

    public bool IsFitWidth => FitMode == FitMode.FitWidth;

    public bool IsFitBest => FitMode == FitMode.FitPage;

    public bool IsFitOriginal => FitMode == FitMode.Original;

    public bool IsThemeBackground => BackgroundTone == ReaderBackgroundTone.Theme;

    public bool IsDarkBackground => BackgroundTone == ReaderBackgroundTone.Dark;

    public bool IsPureBlackBackground => BackgroundTone == ReaderBackgroundTone.PureBlack;

    public bool IsZoomed => Math.Abs(ZoomFactor - 1.0) > 0.01;

    public string ZoomPercentText => $"{Math.Round(ZoomFactor * 100.0).ToString("0", CultureInfo.InvariantCulture)}%";

    public bool HasMultipleChapters => Chapters.Count > 1;

    public bool IsReaderSettingsTabSelected => SelectedSettingsTabIndex == 0;

    public bool IsColorFilterTabSelected => SelectedSettingsTabIndex == 1;

    public float[]? ColorFilterMatrix => _colorFilterMatrix;

    public bool HasActiveColorFilter => !BuildColorFilterSettings().IsIdentity;

    public string BrightnessReadout => FormatSignedPercent(BrightnessFilter);

    public string SaturationReadout => FormatSignedPercent(SaturationFilter);

    public string ContrastReadout => FormatSignedPercent(ContrastFilter);

    public string SepiaReadout => $"{Math.Round(SepiaFilter).ToString("0", CultureInfo.InvariantCulture)}%";

    public string HueReadout => $"{Math.Round(HueFilter).ToString("+#;-#;0", CultureInfo.InvariantCulture)}°";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public MiharuIconKind FullscreenIcon => IsFullscreen ? MiharuIconKind.CornersIn : MiharuIconKind.CornersOut;

    public string FullscreenTooltip => IsFullscreen ? "Exit Fullscreen (F / Esc)" : "Fullscreen (F / F11)";

    /// <summary>
    /// Raised whenever <see cref="ReaderCanvas"/> should redraw (decoded page arrived, navigation, mode/zoom change).
    /// </summary>
    public event EventHandler? RenderInvalidated;

    /// <summary>
    /// Raised when pan offset should be reset (page turn, chapter switch, fit/zoom reset).
    /// </summary>
    public event EventHandler? NavigationResetRequested;

    /// <summary>
    /// Raised when a paged spread turn occurs with <see cref="PageTransitionMode.Smooth"/> active.
    /// </summary>
    public event EventHandler<PageTurnTransitionInfo>? PageTurnTransitionRequested;

    /// <summary>
    /// Raised when Webtoon scroll position should jump to a specific page index (scrubber or chapter start).
    /// </summary>
    public event EventHandler<int>? WebtoonScrollToPageRequested;

    /// <summary>
    /// Raised when HUD activity occurs so the view can reset its auto-hide timer.
    /// </summary>
    public event EventHandler? HudActivityDetected;

    /// <summary>
    /// Raised when the horizontal thumbnail strip should scroll the given 0-based page index into view.
    /// </summary>
    public event EventHandler<int>? ThumbnailScrollToPageRequested;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnHasPreviousChapterChanged(bool value) => PreviousChapterCommand.NotifyCanExecuteChanged();

    partial void OnHasNextChapterChanged(bool value) => NextChapterCommand.NotifyCanExecuteChanged();

    /// Flushes any pending reading progress to SQLite off-thread and deterministically disposes
    /// all cached SkiaSharp pages and active leases. Safe to call multiple times.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _session.ProgressChanged -= OnSessionProgressChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;

        CancelActiveLoad();
        CancelAllThumbnailLoads();
        await FlushPendingProgressAsync().ConfigureAwait(false);
        await FlushPendingItemSettingsAsync().ConfigureAwait(false);
        await FlushPendingLastReadStateAsync().ConfigureAwait(false);

        ReleaseActiveLeases();
        DetachAllThumbnailBitmaps();
        _thumbnailCache.Dispose();
        _localThumbnailGate.Dispose();
        _onlineThumbnailGate.Dispose();
        await _cacheCoordinator.DisposeAsync().ConfigureAwait(false);
        await DisposeChapterProvidersAsync().ConfigureAwait(false);
    }

    private async Task SwitchToChapterGuardedAsync(Guid chapterId, int initialPageIndex)
    {
        if (Interlocked.Exchange(ref _isSwitchingChapter, 1) != 0)
        {
            return;
        }

        try
        {
            await SwitchToChapterAsync(chapterId, initialPageIndex).ConfigureAwait(true);
        }
        finally
        {
            Interlocked.Exchange(ref _isSwitchingChapter, 0);
        }
    }

    private async Task SwitchToChapterAsync(Guid chapterId, int initialPageIndex)
    {
        await FlushPendingProgressAsync().ConfigureAwait(true);
        if (_closed)
        {
            return;
        }

        NavigationResult result = _session.GoToChapter(chapterId, initialPageIndex);
        HandleNavigationResult(result, scrollWebtoon: true);
    }

    private void HandleNavigationResult(NavigationResult result, bool scrollWebtoon, int? previousPageIndex = null)
    {
        SyncSessionProperties();

        switch (result.Outcome)
        {
            case NavigationOutcome.ChangedChapter:
                _ = FlushPendingProgressAsync();
                QueueLastReadStateSave();
                NavigationResetRequested?.Invoke(this, EventArgs.Empty);
                _ = LoadActiveChapterAsync(scrollWebtoonToCurrent: true);
                break;

            case NavigationOutcome.Moved:
                QueueLastReadStateSave();
                if (ReadingMode != ReadingMode.Webtoon &&
                    PageTransitionMode == PageTransitionMode.Smooth &&
                    previousPageIndex.HasValue &&
                    previousPageIndex.Value != _session.PageIndex)
                {
                    bool isForward = _session.PageIndex > previousPageIndex.Value;
                    float slideDirection = ReadingDirection == ReadingDirection.RightToLeft
                        ? (isForward ? -1f : 1f)
                        : (isForward ? 1f : -1f);
                    PageTurnTransitionRequested?.Invoke(this, new PageTurnTransitionInfo(slideDirection, _session.PageIndex));
                }

                NavigationResetRequested?.Invoke(this, EventArgs.Empty);
                _ = LoadVisiblePagesAsync();
                if (scrollWebtoon && ReadingMode == ReadingMode.Webtoon)
                {
                    WebtoonScrollToPageRequested?.Invoke(this, _session.PageIndex);
                }

                break;

            case NavigationOutcome.OpenedInterstitial:
                IsHudVisible = true;
                RenderInvalidated?.Invoke(this, EventArgs.Empty);
                break;

            case NavigationOutcome.DismissedInterstitial:
                RenderInvalidated?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private async Task LoadActiveChapterAsync(bool scrollWebtoonToCurrent)
    {
        if (_closed)
        {
            return;
        }

        CancelActiveLoad();
        ReleaseActiveLeases();

        Chapter chapter = _session.CurrentChapter;
        IsLoadingChapter = true;
        ErrorMessage = null;
        RenderInvalidated?.Invoke(this, EventArgs.Empty);

        CancellationTokenSource loadCts = new();
        _activeLoadCts = loadCts;
        CancellationToken ct = loadCts.Token;

        try
        {
            ChapterPageContext context = await GetOrCreateChapterContextAsync(chapter, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || _closed)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || _closed || _session.CurrentChapter.Id != chapter.Id)
                {
                    return;
                }

                _currentChapterDimensions = context.Pages.Count == 0
                    ? []
                    : new PageDimensions[context.Pages.Count];

                _session.UpdateCurrentChapterPages(context.Pages.Count);
                IsLoadingChapter = false;
                RebuildThumbnailsForChapter(chapter.Id, context.Pages.Count);
                SyncSessionProperties();

                if (context.Pages.Count == 0)
                {
                    ErrorMessage = "This chapter contains no readable image pages.";
                    RenderInvalidated?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (scrollWebtoonToCurrent && ReadingMode == ReadingMode.Webtoon)
                {
                    WebtoonScrollToPageRequested?.Invoke(this, _session.PageIndex);
                }
            });

            if (ct.IsCancellationRequested || _closed || context.Pages.Count == 0)
            {
                return;
            }

            await LoadVisiblePagesInternalAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Navigation superseded this chapter load.
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_closed && !ct.IsCancellationRequested)
                {
                    IsLoadingChapter = false;
                    ErrorMessage = $"Could not open chapter: {ex.Message}";
                }
            });
        }
    }

    private async Task LoadVisiblePagesAsync()
    {
        if (_closed || _session.CurrentChapterPageCount == 0)
        {
            return;
        }

        CancelActiveLoad();
        CancellationTokenSource loadCts = new();
        _activeLoadCts = loadCts;

        try
        {
            await LoadVisiblePagesInternalAsync(loadCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer navigation.
        }
    }

    private async Task LoadVisiblePagesInternalAsync(CancellationToken ct)
    {
        Chapter chapter = _session.CurrentChapter;
        int totalPages = _session.CurrentChapterPageCount;
        if (totalPages <= 0)
        {
            return;
        }

        SpreadSlot? spread = _session.CurrentSpread;
        IReadOnlyList<int> pageIndices = spread is not null && spread.LogicalPageIndices.Count > 0
            ? spread.LogicalPageIndices
            : [_session.PageIndex];

        if (_forwardPreloadNextPages.HasValue)
        {
            IReadOnlyList<int> forwardIndices = PixivPreloadWindowCalculator.ComputeForwardWindow(
                _session.PageIndex,
                totalPages,
                _forwardPreloadNextPages.Value,
                pageIndices);

            var desiredKeys = new List<PageCacheKey>(forwardIndices.Count);
            foreach (int idx in forwardIndices)
            {
                desiredKeys.Add(new PageCacheKey(chapter.Id, idx));
            }

            _cacheCoordinator.UpdatePreloadWindow(desiredKeys);
        }
        else
        {
            _cacheCoordinator.UpdatePreloadWindow(chapter.Id, _session.PageIndex, totalPages);
        }

        var loadedLeases = new List<(int PageIndex, PageLease<DecodedPage> Lease)>(pageIndices.Count);
        try
        {
            foreach (int pageIndex in pageIndices)
            {
                ct.ThrowIfCancellationRequested();
                PageLease<DecodedPage> lease = await _cacheCoordinator
                    .GetPageAsync(new PageCacheKey(chapter.Id, pageIndex), ct)
                    .ConfigureAwait(false);
                loadedLeases.Add((pageIndex, lease));
            }
        }
        catch
        {
            foreach ((_, PageLease<DecodedPage> lease) in loadedLeases)
            {
                lease.Dispose();
            }

            throw;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested || _closed || _session.CurrentChapter.Id != chapter.Id)
            {
                foreach ((_, PageLease<DecodedPage> lease) in loadedLeases)
                {
                    lease.Dispose();
                }

                return;
            }

            ReleaseActiveLeases();

            foreach ((int pageIndex, PageLease<DecodedPage> lease) in loadedLeases)
            {
                _activeLeases[pageIndex] = lease;
                UpdateKnownDimensionsOnUi(pageIndex, lease.Page.Width, lease.Page.Height);
            }

            SyncSessionProperties();
            RenderInvalidated?.Invoke(this, EventArgs.Empty);
        });
    }

    private async Task EnsureWebtoonPageLoadedAsync(Guid chapterId, int pageIndex)
    {
        if (_closed)
        {
            return;
        }

        try
        {
            using PageLease<DecodedPage> lease = await _cacheCoordinator
                .GetPageAsync(new PageCacheKey(chapterId, pageIndex))
                .ConfigureAwait(false);

            int width = lease.Page.Width;
            int height = lease.Page.Height;

            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || _session.CurrentChapter.Id != chapterId)
                {
                    return;
                }

                UpdateKnownDimensionsOnUi(pageIndex, width, height);
                RenderInvalidated?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception)
        {
        }
    }

    private void UpdateKnownDimensionsOnUi(int pageIndex, int width, int height)
    {
        if (pageIndex < 0 || pageIndex >= _currentChapterDimensions.Length || width <= 0 || height <= 0)
        {
            return;
        }

        var dims = new PageDimensions(width, height);
        if (_currentChapterDimensions[pageIndex] == dims)
        {
            return;
        }

        _currentChapterDimensions[pageIndex] = dims;
        _session.UpdatePageDimensions(pageIndex, dims);
    }

    private Task<ChapterPageContext> GetOrCreateChapterContextAsync(Chapter chapter, CancellationToken ct)
    {
        Lazy<Task<ChapterPageContext>> lazy = _chapterContexts.GetOrAdd(
            chapter.Id,
            _ => new Lazy<Task<ChapterPageContext>>(() => Task.Run(async () =>
            {
                IPageProvider provider = _mangaSource.CreatePageProvider(chapter);
                IReadOnlyList<PageEntry> pages = await provider.GetPagesAsync(CancellationToken.None).ConfigureAwait(false);
                return new ChapterPageContext(provider, pages);
            })));

        return lazy.Value.WaitAsync(ct);
    }

    private Task<LoadedPage<DecodedPage>> LoadPageOffThreadAsync(PageCacheKey key, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_chaptersById.TryGetValue(key.ChapterId, out Chapter? chapter))
            {
                throw new InvalidOperationException($"Chapter '{key.ChapterId}' not found in reading session.");
            }

            ChapterPageContext context = await GetOrCreateChapterContextAsync(chapter, cancellationToken).ConfigureAwait(false);
            if (key.PageIndex < 0 || key.PageIndex >= context.Pages.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(key), $"Page index {key.PageIndex} is out of bounds.");
            }

            PageEntry entry = context.Pages[key.PageIndex];
            SKBitmap bitmap;
            if (context.Provider is IDirectSkiaPageProvider directProvider)
            {
                bitmap = await directProvider
                    .RenderPageBitmapAsync(entry, MaxDecodedPageWidth, MaxDecodedPageHeight, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await using Stream stream = await context.Provider.OpenPageStreamAsync(entry, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                bitmap = _pageDecoder.DecodeScaledBitmap(stream, MaxDecodedPageWidth, MaxDecodedPageHeight);
            }

            SKImage? image = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                SKRect cropRect = WhiteMarginCropDetector.DetectContentRect(bitmap);
                bitmap.SetImmutable();
                image = SKImage.FromBitmap(bitmap)
                    ?? throw new InvalidOperationException("Failed to create SKImage from decoded page bitmap.");
                bitmap.Dispose();
                bitmap = null!;

                TryPopulateThumbnailFromFullResImage(key.ChapterId, key.PageIndex, image);

                var decoded = new DecodedPage(image, cropRect);
                image = null;
                return new LoadedPage<DecodedPage>(decoded, decoded.EstimatedSizeBytes);
            }
            catch
            {
                image?.Dispose();
                bitmap?.Dispose();
                throw;
            }
        }, cancellationToken);

    private void SyncSessionProperties()
    {
        Chapter current = _session.CurrentChapter;
        ChapterTitle = current.Title;
        TotalPages = Math.Max(1, _session.CurrentChapterPageCount);
        CurrentPageNumber = _session.CurrentChapterPageCount > 0
            ? Math.Clamp(_session.PageIndex + 1, 1, _session.CurrentChapterPageCount)
            : 1;
        PageReadout = _session.CurrentChapterPageCount > 0
            ? $"{CurrentPageNumber} / {_session.CurrentChapterPageCount}"
            : "0 / 0";

        _isSyncingScrubber = true;
        ScrubberPageNumber = CurrentPageNumber;
        _isSyncingScrubber = false;

        _isSyncingChapterPicker = true;
        SelectedChapter = current;
        _isSyncingChapterPicker = false;

        HasPreviousChapter = _session.HasPreviousChapter;
        HasNextChapter = _session.HasNextChapter;

        SyncThumbnailSelection();
        if (IsThumbnailStripOpen)
        {
            ThumbnailScrollToPageRequested?.Invoke(this, _session.PageIndex);
        }

        bool showingInterstitial = _session.ViewState == SessionViewState.ShowingInterstitial && _session.ActiveInterstitial is not null;
        IsShowingInterstitial = showingInterstitial;
        if (showingInterstitial && _session.ActiveInterstitial is { } interstitial)
        {
            InterstitialHeadline = interstitial.Direction == InterstitialDirection.Forward
                ? $"Finished {interstitial.CurrentChapter.Title}"
                : $"Beginning of {interstitial.CurrentChapter.Title}";
            InterstitialSubtext = interstitial.Direction == InterstitialDirection.Forward
                ? $"Next: {interstitial.TargetChapter.Title}"
                : $"Previous: {interstitial.TargetChapter.Title}";
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_closed)
            {
                IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
                RenderInvalidated?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void CancelActiveLoad()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _activeLoadCts, null);
        cts?.Cancel();
        cts?.Dispose();
    }

    private void ReleaseActiveLeases()
    {
        foreach (PageLease<DecodedPage> lease in _activeLeases.Values)
        {
            lease.Dispose();
        }

        _activeLeases.Clear();
    }

    private sealed record ChapterPageContext(IPageProvider Provider, IReadOnlyList<PageEntry> Pages);
}

/// <summary>
/// Describes a paged Reader spread transition direction and target page index.
/// </summary>
public readonly record struct PageTurnTransitionInfo(float DirectionSign, int TargetPageIndex);
