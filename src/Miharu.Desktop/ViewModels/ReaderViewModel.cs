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

    partial void OnSeriesTitleChanged(string value)
    {
        OnPropertyChanged(nameof(PrimaryHudTitle));
        OnPropertyChanged(nameof(SecondaryHudTitle));
        OnPropertyChanged(nameof(HasSecondaryHudTitle));
    }

    partial void OnChapterTitleChanged(string value)
    {
        OnPropertyChanged(nameof(PrimaryHudTitle));
        OnPropertyChanged(nameof(SecondaryHudTitle));
        OnPropertyChanged(nameof(HasSecondaryHudTitle));
    }

    partial void OnReadingModeChanged(ReadingMode value)
    {
        OnPropertyChanged(nameof(IsSinglePageMode));
        OnPropertyChanged(nameof(IsDoublePageMode));
        OnPropertyChanged(nameof(IsWebtoonMode));
        OnPropertyChanged(nameof(IsLeftToRightDirection));
        OnPropertyChanged(nameof(IsRightToLeftDirection));
        OnPropertyChanged(nameof(IsVerticalDirection));
        OnPropertyChanged(nameof(CurrentReadingModeLabel));
        OnPropertyChanged(nameof(CurrentReadingModeIcon));
    }

    partial void OnReadingDirectionChanged(ReadingDirection value)
    {
        OnPropertyChanged(nameof(IsRightToLeft));
        OnPropertyChanged(nameof(IsLeftToRight));
        OnPropertyChanged(nameof(IsLeftToRightDirection));
        OnPropertyChanged(nameof(IsRightToLeftDirection));
    }

    partial void OnFitModeChanged(FitMode value)
    {
        OnPropertyChanged(nameof(IsFitHeight));
        OnPropertyChanged(nameof(IsFitWidth));
        OnPropertyChanged(nameof(IsFitBest));
        OnPropertyChanged(nameof(IsFitOriginal));
        OnPropertyChanged(nameof(CurrentFitModeLabel));
        OnPropertyChanged(nameof(CurrentFitModeIcon));
    }

    partial void OnPageTransitionModeChanged(PageTransitionMode value)
    {
        OnPropertyChanged(nameof(IsDefaultPageTransition));
        OnPropertyChanged(nameof(IsSmoothPageTransition));
    }

    partial void OnIsModePopupOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyTopMenuOpen));
        if (value)
        {
            IsFitPopupOpen = false;
            IsSettingsOpen = false;
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    partial void OnIsFitPopupOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyTopMenuOpen));
        if (value)
        {
            IsModePopupOpen = false;
            IsSettingsOpen = false;
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    partial void OnBackgroundToneChanged(ReaderBackgroundTone value)
    {
        OnPropertyChanged(nameof(IsThemeBackground));
        OnPropertyChanged(nameof(IsDarkBackground));
        OnPropertyChanged(nameof(IsPureBlackBackground));
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
    }

    partial void OnZoomFactorChanged(double value)
    {
        OnPropertyChanged(nameof(IsZoomed));
        OnPropertyChanged(nameof(ZoomPercentText));
    }

    partial void OnIsFullscreenChanged(bool value)
    {
        OnPropertyChanged(nameof(FullscreenIcon));
        OnPropertyChanged(nameof(FullscreenTooltip));
    }

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnHasPreviousChapterChanged(bool value) => PreviousChapterCommand.NotifyCanExecuteChanged();

    partial void OnHasNextChapterChanged(bool value) => NextChapterCommand.NotifyCanExecuteChanged();

    partial void OnScrubberPageNumberChanged(double value)
    {
        if (_isSyncingScrubber || _closed)
        {
            return;
        }

        int targetIndex = Math.Clamp((int)Math.Round(value) - 1, 0, Math.Max(0, _session.CurrentChapterPageCount - 1));
        if (targetIndex == _session.PageIndex)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(targetIndex);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedChapterChanged(Chapter? value)
    {
        if (_isSyncingChapterPicker || value is null || _closed || value.Id == _session.CurrentChapter.Id)
        {
            return;
        }

        _ = SwitchToChapterAsync(value.Id, initialPageIndex: 0);
    }

    partial void OnSelectedSettingsTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsReaderSettingsTabSelected));
        OnPropertyChanged(nameof(IsColorFilterTabSelected));
    }

    partial void OnAutoCropWhiteMarginsChanged(bool value)
    {
        if (_isInitializingSettings || _closed)
        {
            return;
        }

        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsGrayscaleFilterChanged(bool value) => OnColorFilterValueChanged();

    partial void OnBrightnessFilterChanged(double value)
    {
        OnPropertyChanged(nameof(BrightnessReadout));
        OnColorFilterValueChanged();
    }

    partial void OnSaturationFilterChanged(double value)
    {
        OnPropertyChanged(nameof(SaturationReadout));
        OnColorFilterValueChanged();
    }

    partial void OnContrastFilterChanged(double value)
    {
        OnPropertyChanged(nameof(ContrastReadout));
        OnColorFilterValueChanged();
    }

    partial void OnSepiaFilterChanged(double value)
    {
        OnPropertyChanged(nameof(SepiaReadout));
        OnColorFilterValueChanged();
    }

    partial void OnHueFilterChanged(double value)
    {
        OnPropertyChanged(nameof(HueReadout));
        OnColorFilterValueChanged();
    }

    /// <summary>
    /// Synchronizes fullscreen state from <see cref="MainWindow"/>.
    /// </summary>
    public void SyncFullscreenState(bool isFullscreen) => IsFullscreen = isFullscreen;

    /// <summary>
    /// Returns an independent ref-counted lease for <paramref name="pageIndex"/> if decoded in memory,
    /// or <see langword="null"/> if still loading. Caller owns and must dispose the returned lease.
    /// </summary>
    public PageLease<DecodedPage>? TryAcquireRenderLease(int pageIndex)
    {
        if (_closed)
        {
            return null;
        }

        if (_activeLeases.TryGetValue(pageIndex, out PageLease<DecodedPage>? activeLease) && !activeLease.IsDisposed)
        {
            try
            {
                return activeLease.AcquireDuplicate();
            }
            catch (ObjectDisposedException)
            {
                // Fall through to cache lookup.
            }
        }

        var key = new PageCacheKey(_session.CurrentChapter.Id, pageIndex);
        return _cacheCoordinator.TryGetCachedPage(key, out PageLease<DecodedPage>? cachedLease)
            ? cachedLease
            : null;
    }

    public PageDimensions GetKnownPageDimensions(int pageIndex) =>
        pageIndex >= 0 && pageIndex < _currentChapterDimensions.Length
            ? _currentChapterDimensions[pageIndex]
            : default;

    public IReadOnlyList<PageDimensions> GetAllPageDimensions() => _currentChapterDimensions;

    /// <summary>
    /// Called by <see cref="ReaderCanvas"/> in Webtoon mode when scroll position changes the visible range.
    /// </summary>
    public void NotifyWebtoonViewport(int anchorPageIndex, int firstBufferedIndex, int lastBufferedIndex)
    {
        if (_closed || _session.ReadingMode != ReadingMode.Webtoon || _session.CurrentChapterPageCount == 0)
        {
            return;
        }

        Guid chapterId = _session.CurrentChapter.Id;

        if (anchorPageIndex >= 0 && anchorPageIndex != _session.PageIndex)
        {
            _session.GoToPage(anchorPageIndex);
            SyncSessionProperties();
        }

        int clampedFirst = Math.Clamp(firstBufferedIndex, 0, _session.CurrentChapterPageCount - 1);
        int effectiveLast = _forwardPreloadNextPages.HasValue
            ? Math.Max(lastBufferedIndex, _session.PageIndex + _forwardPreloadNextPages.Value)
            : lastBufferedIndex;
        int clampedLast = Math.Clamp(effectiveLast, clampedFirst, _session.CurrentChapterPageCount - 1);

        var desired = new List<PageCacheKey>(clampedLast - clampedFirst + 1);
        for (int i = clampedFirst; i <= clampedLast; i++)
        {
            desired.Add(new PageCacheKey(chapterId, i));
        }

        _cacheCoordinator.UpdatePreloadWindow(desired);

        // Ensure visible pages that are not yet cached trigger a UI invalidation when they complete.
        for (int i = clampedFirst; i <= clampedLast; i++)
        {
            var key = new PageCacheKey(chapterId, i);
            if (!_cacheCoordinator.TryGetCachedPage(key, out PageLease<DecodedPage>? existing))
            {
                _ = EnsureWebtoonPageLoadedAsync(chapterId, i);
            }
            else
            {
                existing.Dispose();
            }
        }
    }

    public double SetZoomFactor(double zoomFactor)
    {
        _session.SetZoomFactor(zoomFactor);
        ZoomFactor = _session.ZoomFactor;
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        return ZoomFactor;
    }

    public void HandleLeftZoneClick()
    {
        if (IsRightToLeft)
        {
            NextPage();
        }
        else
        {
            PreviousPage();
        }
    }

    public void HandleRightZoneClick()
    {
        if (IsRightToLeft)
        {
            PreviousPage();
        }
        else
        {
            NextPage();
        }
    }

    public void RevealHud()
    {
        IsHudVisible = true;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    public void HideHud()
    {
        if (IsSettingsOpen || IsThumbnailStripOpen || IsAnyTopMenuOpen || IsShowingInterstitial)
        {
            return;
        }

        IsHudVisible = false;
    }

    [RelayCommand]
    private void ToggleHud()
    {
        if (IsAnyTopMenuOpen)
        {
            CloseTopPopups();
            return;
        }

        if (IsSettingsOpen)
        {
            IsSettingsOpen = false;
            return;
        }

        if (IsHudVisible)
        {
            IsModePopupOpen = false;
            IsFitPopupOpen = false;
            IsThumbnailStripOpen = false;
            IsHudVisible = false;
        }
        else
        {
            IsHudVisible = true;
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void ToggleModePopup()
    {
        if (_closed)
        {
            return;
        }

        IsModePopupOpen = !IsModePopupOpen;
    }

    [RelayCommand]
    private void ToggleFitPopup()
    {
        if (_closed)
        {
            return;
        }

        IsFitPopupOpen = !IsFitPopupOpen;
    }

    [RelayCommand]
    private void CloseTopPopups()
    {
        IsModePopupOpen = false;
        IsFitPopupOpen = false;
    }

    [RelayCommand]
    private void SelectReadingModeFromMenu(ReadingMode mode)
    {
        IsModePopupOpen = false;
        SetReadingMode(mode);
    }

    [RelayCommand]
    private void SelectFitModeFromMenu(FitMode fitMode)
    {
        IsFitPopupOpen = false;
        SetFitMode(fitMode);
    }

    [RelayCommand]
    private void SetPageTransitionMode(PageTransitionMode mode)
    {
        if (_closed || !Enum.IsDefined(mode))
        {
            return;
        }

        PageTransitionMode = mode;
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleThumbnailStrip()
    {
        IsThumbnailStripOpen = !IsThumbnailStripOpen;
        if (IsThumbnailStripOpen)
        {
            IsHudVisible = true;
            SyncThumbnailSelection();
            ThumbnailScrollToPageRequested?.Invoke(this, _session.PageIndex);
            foreach (ReaderThumbnailItemViewModel item in Thumbnails)
            {
                if (item.IsRealized && item.Thumbnail is null)
                {
                    RequestThumbnailLoad(item);
                }
            }
        }
        else
        {
            CancelAllThumbnailLoads();
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void CloseThumbnailStrip()
    {
        if (!IsThumbnailStripOpen)
        {
            return;
        }

        IsThumbnailStripOpen = false;
        CancelAllThumbnailLoads();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void JumpToThumbnailPage(ReaderThumbnailItemViewModel? item)
    {
        if (item is null || _closed || _session.CurrentChapterPageCount == 0)
        {
            return;
        }

        int targetIndex = Math.Clamp(item.PageIndex, 0, Math.Max(0, _session.CurrentChapterPageCount - 1));
        if (targetIndex == _session.PageIndex)
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(targetIndex);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Marks a thumbnail tile container as realized by the virtualized strip and starts lazy decoding
    /// only when <see cref="IsThumbnailStripOpen"/> is <see langword="true"/>.
    /// </summary>
    public void NotifyThumbnailContainerPrepared(ReaderThumbnailItemViewModel item)
    {
        item.IsRealized = true;
        if (IsThumbnailStripOpen && !_closed && item.ChapterId == _session.CurrentChapter.Id)
        {
            RequestThumbnailLoad(item);
        }
    }

    /// <summary>
    /// Cancels in-flight decoding and safely detaches/unpins the thumbnail bitmap when a container is recycled.
    /// </summary>
    public void NotifyThumbnailContainerClearing(ReaderThumbnailItemViewModel item)
    {
        item.IsRealized = false;
        CancelThumbnailLoad(item);
        DetachThumbnailBitmap(item);
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        if (IsSettingsOpen)
        {
            CloseTopPopups();
            IsHudVisible = true;
        }
        else
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen)
        {
            return;
        }

        IsSettingsOpen = false;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void NextPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.Next();
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.Previous();
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void FirstPage()
    {
        if (_closed)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(0);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand]
    private void LastPage()
    {
        if (_closed || _session.CurrentChapterPageCount <= 0)
        {
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(_session.CurrentChapterPageCount - 1);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
    }

    [RelayCommand(CanExecute = nameof(HasPreviousChapter))]
    private void PreviousChapter()
    {
        if (!HasPreviousChapter || _closed)
        {
            return;
        }

        Chapter target = Chapters[_session.ChapterIndex - 1];
        _ = SwitchToChapterGuardedAsync(target.Id, initialPageIndex: 0);
    }

    [RelayCommand(CanExecute = nameof(HasNextChapter))]
    private void NextChapter()
    {
        if (!HasNextChapter || _closed)
        {
            return;
        }

        Chapter target = Chapters[_session.ChapterIndex + 1];
        _ = SwitchToChapterGuardedAsync(target.Id, initialPageIndex: 0);
    }

    [RelayCommand]
    private void SelectReaderSettingsTab() => SelectedSettingsTabIndex = 0;

    [RelayCommand]
    private void SelectColorFilterTab() => SelectedSettingsTabIndex = 1;

    [RelayCommand]
    private void ResetColorFilters()
    {
        if (_closed)
        {
            return;
        }

        _isInitializingSettings = true;
        try
        {
            IsGrayscaleFilter = false;
            BrightnessFilter = 0.0;
            SaturationFilter = 0.0;
            ContrastFilter = 0.0;
            SepiaFilter = 0.0;
            HueFilter = 0.0;
        }
        finally
        {
            _isInitializingSettings = false;
        }

        OnPropertyChanged(nameof(BrightnessReadout));
        OnPropertyChanged(nameof(SaturationReadout));
        OnPropertyChanged(nameof(ContrastReadout));
        OnPropertyChanged(nameof(SepiaReadout));
        OnPropertyChanged(nameof(HueReadout));
        OnColorFilterValueChanged();
    }

    [RelayCommand]
    private void ConfirmInterstitial()
    {
        if (_closed)
        {
            return;
        }

        NavigationResult result = _session.ConfirmInterstitial();
        HandleNavigationResult(result, scrollWebtoon: true);
    }

    [RelayCommand]
    private void DismissInterstitial()
    {
        if (_closed)
        {
            return;
        }

        NavigationResult result = _session.DismissInterstitial();
        HandleNavigationResult(result, scrollWebtoon: false);
    }

    [RelayCommand]
    private void SetReadingMode(ReadingMode mode)
    {
        if (_closed)
        {
            return;
        }

        if (mode == ReadingMode.Webtoon)
        {
            if (_session.ReadingMode != ReadingMode.Webtoon)
            {
                _lastNonWebtoonMode = _session.ReadingMode;
            }
        }
        else
        {
            _lastNonWebtoonMode = mode;
            if (_session.ReadingDirection != _lastHorizontalDirection)
            {
                _session.SetReadingDirection(_lastHorizontalDirection);
                ReadingDirection = _session.ReadingDirection;
            }
        }

        _session.SetReadingMode(mode);
        ReadingMode = _session.ReadingMode;

        if (mode == ReadingMode.Webtoon && FitMode == FitMode.FitHeight)
        {
            _session.SetFitMode(FitMode.FitWidth);
            FitMode = _session.FitMode;
        }

        SyncSessionProperties();
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
        _ = LoadVisiblePagesAsync();

        if (mode == ReadingMode.Webtoon)
        {
            WebtoonScrollToPageRequested?.Invoke(this, _session.PageIndex);
        }

        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetReadingDirection(ReadingDirection direction)
    {
        if (_closed)
        {
            return;
        }

        if (direction == ReadingDirection.TopToBottom)
        {
            SetReadingMode(ReadingMode.Webtoon);
            return;
        }

        _lastHorizontalDirection = direction;
        bool wasWebtoon = _session.ReadingMode == ReadingMode.Webtoon;
        _session.SetReadingDirection(direction);
        ReadingDirection = _session.ReadingDirection;

        if (wasWebtoon)
        {
            ReadingMode restoredMode = _lastNonWebtoonMode != ReadingMode.Webtoon
                ? _lastNonWebtoonMode
                : ReadingMode.SinglePage;
            _session.SetReadingMode(restoredMode);
            ReadingMode = _session.ReadingMode;
            SyncSessionProperties();
            NavigationResetRequested?.Invoke(this, EventArgs.Empty);
            _ = LoadVisiblePagesAsync();
        }
        else
        {
            SyncSessionProperties();
            RenderInvalidated?.Invoke(this, EventArgs.Empty);
        }

        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleOffsetFirstPage()
    {
        if (_closed)
        {
            return;
        }

        _session.SetOffsetFirstPage(!_session.OffsetFirstPage);
        OffsetFirstPage = _session.OffsetFirstPage;
        SyncSessionProperties();
        _ = LoadVisiblePagesAsync();
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetFitMode(FitMode fitMode)
    {
        if (_closed)
        {
            return;
        }

        _session.SetFitMode(fitMode);
        FitMode = _session.FitMode;
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SetBackgroundTone(ReaderBackgroundTone tone)
    {
        BackgroundTone = tone;
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ZoomIn() => SetZoomFactor(ZoomFactor * 1.2);

    [RelayCommand]
    private void ZoomOut() => SetZoomFactor(ZoomFactor / 1.2);

    [RelayCommand]
    private void ResetZoom()
    {
        SetZoomFactor(1.0);
        NavigationResetRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleFullscreen()
    {
        _onFullscreenRequested(!IsFullscreen);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private Task ExitReaderAsync() => _onExitRequested();

    /// <summary>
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

    private void OnSessionProgressChanged(object? sender, ReadingProgress progress)
    {
        if (_closed || _saveProgressAsync is null || progress.TotalPages <= 0)
        {
            return;
        }

        _pendingProgress = progress;
        ScheduleDebouncedProgressSave();
    }

    private void ScheduleDebouncedProgressSave()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _progressDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _progressDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ProgressDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingProgressAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingProgressAsync()
    {
        CancellationTokenSource? debounceCts = Interlocked.Exchange(ref _progressDebounceCts, null);
        debounceCts?.Cancel();
        debounceCts?.Dispose();

        if (_saveProgressAsync is null)
        {
            Interlocked.Exchange(ref _pendingProgress, null);
            return;
        }

        ReadingProgress? toSave = Interlocked.Exchange(ref _pendingProgress, null);
        if (toSave is null && _session.CurrentChapterPageCount > 0)
        {
            toSave = _session.CreateProgressSnapshot();
        }

        if (toSave is null || toSave.TotalPages <= 0)
        {
            return;
        }

        try
        {
            await _saveProgressAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingProgressAsync", ex);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed)
            {
                return;
            }

            IsHudAutoHideEnabled = settings.IsHudAutoHideEnabled;
            if (_isOnlinePixivStream)
            {
                _forwardPreloadNextPages = PixivPreloadWindowCalculator.ClampPreloadCount(settings.PixivPreloadNextPages);
            }
        });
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

    private void OnColorFilterValueChanged()
    {
        if (_isInitializingSettings || _closed)
        {
            return;
        }

        _colorFilterMatrix = ColorFilterMatrixBuilder.BuildMatrix(BuildColorFilterSettings());
        OnPropertyChanged(nameof(HasActiveColorFilter));
        RenderInvalidated?.Invoke(this, EventArgs.Empty);
        QueueItemSettingsSave();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    private ReaderColorFilterSettings BuildColorFilterSettings() => new(
        IsGrayscale: IsGrayscaleFilter,
        Brightness: BrightnessFilter,
        Saturation: SaturationFilter,
        Contrast: ContrastFilter,
        Sepia: SepiaFilter,
        Hue: HueFilter);

    private void QueueItemSettingsSave()
    {
        if (_closed || _isInitializingSettings || _saveItemSettingsAsync is null ||
            _persistenceSourceKind is null || string.IsNullOrWhiteSpace(_persistenceItemKey))
        {
            return;
        }

        _pendingItemSettings = new ReaderItemSettings(
            SourceKind: _persistenceSourceKind.Value,
            ItemKey: _persistenceItemKey,
            ReadingMode: _session.ReadingMode,
            ReadingDirection: _lastHorizontalDirection,
            FitMode: FromLayoutFitMode(_session.FitMode),
            OffsetFirstPage: _session.OffsetFirstPage,
            AutoCropWhiteMargins: AutoCropWhiteMargins,
            ColorFilter: BuildColorFilterSettings(),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            PageTransition: PageTransitionMode);

        CancellationTokenSource? previous = Interlocked.Exchange(ref _itemSettingsDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _itemSettingsDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ItemSettingsDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingItemSettingsAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingItemSettingsAsync()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _itemSettingsDebounceCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (_saveItemSettingsAsync is null)
        {
            Interlocked.Exchange(ref _pendingItemSettings, null);
            return;
        }

        ReaderItemSettings? toSave = Interlocked.Exchange(ref _pendingItemSettings, null);
        if (toSave is null)
        {
            return;
        }

        try
        {
            await _saveItemSettingsAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingItemSettingsAsync", ex);
        }
    }

    private void QueueLastReadStateSave()
    {
        if (_closed || _saveLastReadStateAsync is null ||
            _lastReadSourceType is null || string.IsNullOrWhiteSpace(_lastReadItemKey))
        {
            return;
        }

        string? chapterKey = _lastReadSourceType switch
        {
            LastReadSourceType.Library => _session.CurrentChapter.Id.ToString("D"),
            LastReadSourceType.MangaDex => _session.CurrentChapter.ExternalId,
            _ => null
        };

        _pendingLastReadState = new LastReadState(
            SourceType: _lastReadSourceType.Value,
            ItemKey: _lastReadItemKey,
            ChapterKey: chapterKey,
            PageIndex: Math.Max(0, _session.PageIndex),
            UpdatedAtUtc: DateTimeOffset.UtcNow);

        CancellationTokenSource? previous = Interlocked.Exchange(ref _lastReadDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _lastReadDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ProgressDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingLastReadStateAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingLastReadStateAsync()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _lastReadDebounceCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (_saveLastReadStateAsync is null)
        {
            Interlocked.Exchange(ref _pendingLastReadState, null);
            return;
        }

        LastReadState? toSave = Interlocked.Exchange(ref _pendingLastReadState, null);
        if (toSave is null && _lastReadSourceType is not null && !string.IsNullOrWhiteSpace(_lastReadItemKey))
        {
            toSave = new LastReadState(
                SourceType: _lastReadSourceType.Value,
                ItemKey: _lastReadItemKey,
                ChapterKey: _lastReadSourceType switch
                {
                    LastReadSourceType.Library => _session.CurrentChapter.Id.ToString("D"),
                    LastReadSourceType.MangaDex => _session.CurrentChapter.ExternalId,
                    _ => null
                },
                PageIndex: Math.Max(0, _session.PageIndex),
                UpdatedAtUtc: DateTimeOffset.UtcNow);
        }

        if (toSave is null)
        {
            return;
        }

        try
        {
            await _saveLastReadStateAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingLastReadStateAsync", ex);
        }
    }

    private async Task DisposeChapterProvidersAsync()
    {
        foreach (Lazy<Task<ChapterPageContext>> lazy in _chapterContexts.Values)
        {
            if (!lazy.IsValueCreated)
            {
                continue;
            }

            try
            {
                ChapterPageContext ctx = await lazy.Value.ConfigureAwait(false);
                if (ctx.Provider is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            catch
            {
                // Ignore failed chapter contexts during teardown.
            }
        }

        _chapterContexts.Clear();
    }

    private void RebuildThumbnailsForChapter(Guid chapterId, int pageCount)
    {
        if (_thumbnailChapterId != chapterId)
        {
            CancelAllThumbnailLoads();
            DetachAllThumbnailBitmaps();
            if (_thumbnailChapterId != Guid.Empty)
            {
                _thumbnailCache.ClearChapter(_thumbnailChapterId);
            }

            _thumbnailChapterId = chapterId;
        }

        Thumbnails.Clear();
        for (int i = 0; i < pageCount; i++)
        {
            Thumbnails.Add(new ReaderThumbnailItemViewModel(chapterId, i));
        }

        SyncThumbnailSelection();
    }

    private void SyncThumbnailSelection()
    {
        if (Thumbnails.Count == 0)
        {
            return;
        }

        SpreadSlot? spread = _session.CurrentSpread;
        IReadOnlyList<int> activeIndices = spread is not null && spread.LogicalPageIndices.Count > 0
            ? spread.LogicalPageIndices
            : [_session.PageIndex];

        for (int i = 0; i < Thumbnails.Count; i++)
        {
            ReaderThumbnailItemViewModel tile = Thumbnails[i];
            bool isActive = false;
            for (int j = 0; j < activeIndices.Count; j++)
            {
                if (activeIndices[j] == tile.PageIndex)
                {
                    isActive = true;
                    break;
                }
            }

            tile.IsCurrentPage = isActive;
        }
    }

    private void RequestThumbnailLoad(ReaderThumbnailItemViewModel item)
    {
        if (_closed || !IsThumbnailStripOpen || !item.IsRealized || item.ChapterId != _session.CurrentChapter.Id)
        {
            return;
        }

        if (item.Thumbnail is not null)
        {
            return;
        }

        var key = new ThumbnailCacheKey(item.ChapterId, item.PageIndex);
        if (_thumbnailCache.TryAcquire(key, out IDisposable? cached) && cached is Bitmap cachedBitmap)
        {
            item.HasPinnedCacheRef = true;
            item.IsLoading = false;
            item.Thumbnail = cachedBitmap;
            return;
        }

        if (item.LoadCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        item.LoadCts = cts;
        item.IsLoading = true;
        CancellationToken ct = cts.Token;

        _ = LoadThumbnailOffThreadAsync(item, key, ct);
    }

    private async Task LoadThumbnailOffThreadAsync(
        ReaderThumbnailItemViewModel item,
        ThumbnailCacheKey key,
        CancellationToken ct)
    {
        bool acquiredGate = false;
        SemaphoreSlim? gate = null;

        try
        {
            if (!_chaptersById.TryGetValue(key.ChapterId, out Chapter? chapter))
            {
                return;
            }

            // 1. Fast path: reuse already-decoded full-resolution page from PageCacheCoordinator (zero I/O).
            if (_cacheCoordinator.TryGetCachedPage(new PageCacheKey(key.ChapterId, key.PageIndex), out PageLease<DecodedPage>? lease))
            {
                using (lease)
                {
                    using SKBitmap scaled = DownscaleSkImageToBgra(lease.Page.Image, MaxThumbnailWidth, MaxThumbnailHeight);
                    await StoreAndAssignThumbnailAsync(item, key, scaled, ct).ConfigureAwait(false);
                    return;
                }
            }

            ChapterPageContext context = await GetOrCreateChapterContextAsync(chapter, ct).ConfigureAwait(false);
            if (key.PageIndex < 0 || key.PageIndex >= context.Pages.Count)
            {
                return;
            }

            PageEntry entry = context.Pages[key.PageIndex];

            // 2. Solid .cb7/.cbr safety: never advance or reset the sequential IReader from the thumbnail strip.
            if (context.Provider is ISolidArchiveCacheProbe { IsSequentialSolidArchive: true } solidProbe)
            {
                if (solidProbe.TryOpenCachedPageStream(entry, out Stream? cachedStream) && cachedStream is not null)
                {
                    await using (cachedStream.ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        using SKBitmap decoded = _pageDecoder.DecodeScaledBitmap(cachedStream, MaxThumbnailWidth, MaxThumbnailHeight);
                        await StoreAndAssignThumbnailAsync(item, key, decoded, ct).ConfigureAwait(false);
                    }
                }

                return;
            }

            // 3. Online sources (Pixiv / MangaDex): polite scroll-settle debounce + single-flight gate.
            if (_isOnlinePixivStream)
            {
                await Task.Delay(OnlineThumbnailDebounceMs, ct).ConfigureAwait(false);
                gate = _onlineThumbnailGate;
            }
            else
            {
                gate = _localThumbnailGate;
            }

            await gate.WaitAsync(ct).ConfigureAwait(false);
            acquiredGate = true;
            ct.ThrowIfCancellationRequested();

            SKBitmap bitmap;
            if (context.Provider is IDirectSkiaPageProvider directProvider)
            {
                bitmap = await directProvider
                    .RenderPageBitmapAsync(entry, MaxThumbnailWidth, MaxThumbnailHeight, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                await using Stream stream = await context.Provider.OpenPageStreamAsync(entry, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                bitmap = _pageDecoder.DecodeScaledBitmap(stream, MaxThumbnailWidth, MaxThumbnailHeight);
            }

            using (bitmap)
            {
                await StoreAndAssignThumbnailAsync(item, key, bitmap, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception)
        {
            // Keep placeholder tile cleanly on transient decode/network errors.
        }
        finally
        {
            if (acquiredGate && gate is not null)
            {
                try
                {
                    gate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (item.LoadCts is not null && item.LoadCts.Token == ct)
                {
                    item.LoadCts.Dispose();
                    item.LoadCts = null;
                }

                item.IsLoading = false;
            });
        }
    }

    private void TryPopulateThumbnailFromFullResImage(Guid chapterId, int pageIndex, SKImage image)
    {
        if (_closed || !IsThumbnailStripOpen || chapterId != _session.CurrentChapter.Id)
        {
            return;
        }

        var key = new ThumbnailCacheKey(chapterId, pageIndex);
        if (_thumbnailCache.TryAcquire(key, out _))
        {
            _thumbnailCache.Release(key);
            return;
        }

        try
        {
            using SKBitmap scaled = DownscaleSkImageToBgra(image, MaxThumbnailWidth, MaxThumbnailHeight);
            (WriteableBitmap wb, long sizeBytes) = ReaderThumbnailCache.CreateWriteableBitmapFromSkia(scaled);
            _ = _thumbnailCache.Store(key, wb, sizeBytes, acquirePin: false);

            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || !IsThumbnailStripOpen || chapterId != _session.CurrentChapter.Id)
                {
                    return;
                }

                if (pageIndex >= 0 && pageIndex < Thumbnails.Count)
                {
                    ReaderThumbnailItemViewModel tile = Thumbnails[pageIndex];
                    if (tile.ChapterId == chapterId && tile.IsRealized && tile.Thumbnail is null &&
                        _thumbnailCache.TryAcquire(key, out IDisposable? cached) && cached is Bitmap cachedBitmap)
                    {
                        tile.HasPinnedCacheRef = true;
                        tile.Thumbnail = cachedBitmap;
                    }
                }
            });
        }
        catch
        {
            // Non-critical progressive enhancement.
        }
    }

    private async Task StoreAndAssignThumbnailAsync(
        ReaderThumbnailItemViewModel item,
        ThumbnailCacheKey key,
        SKBitmap source,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        (WriteableBitmap wb, long sizeBytes) = ReaderThumbnailCache.CreateWriteableBitmapFromSkia(source);
        IDisposable stored = _thumbnailCache.Store(key, wb, sizeBytes, acquirePin: true);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested || _closed || !IsThumbnailStripOpen || !item.IsRealized || item.ChapterId != _session.CurrentChapter.Id)
            {
                _thumbnailCache.Release(key);
                return;
            }

            if (item.HasPinnedCacheRef)
            {
                item.Thumbnail = null;
                _thumbnailCache.Release(key);
                item.HasPinnedCacheRef = false;
            }

            item.HasPinnedCacheRef = true;
            item.Thumbnail = stored as Bitmap;
            item.IsLoading = false;
        });
    }

    private static SKBitmap DownscaleSkImageToBgra(SKImage source, int maxWidth, int maxHeight)
    {
        float scale = 1f;
        if (source.Width > maxWidth)
        {
            scale = MathF.Min(scale, (float)maxWidth / source.Width);
        }

        if (source.Height > maxHeight)
        {
            scale = MathF.Min(scale, (float)maxHeight / source.Height);
        }

        int targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
        int targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
        var info = new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawImage(source, new SKRect(0, 0, targetWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            canvas.Flush();
        }

        return bitmap;
    }

    private static void CancelThumbnailLoad(ReaderThumbnailItemViewModel item)
    {
        CancellationTokenSource? cts = item.LoadCts;
        item.LoadCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }

            cts.Dispose();
        }

        item.IsLoading = false;
    }

    private void CancelAllThumbnailLoads()
    {
        for (int i = 0; i < Thumbnails.Count; i++)
        {
            CancelThumbnailLoad(Thumbnails[i]);
        }
    }

    private void DetachThumbnailBitmap(ReaderThumbnailItemViewModel item)
    {
        item.Thumbnail = null;
        if (item.HasPinnedCacheRef)
        {
            item.HasPinnedCacheRef = false;
            _thumbnailCache.Release(new ThumbnailCacheKey(item.ChapterId, item.PageIndex));
        }
    }

    private void DetachAllThumbnailBitmaps()
    {
        for (int i = 0; i < Thumbnails.Count; i++)
        {
            DetachThumbnailBitmap(Thumbnails[i]);
        }
    }

    private static FitMode ToLayoutFitMode(ReaderFitPreference pref) => pref switch
    {
        ReaderFitPreference.FitWidth => FitMode.FitWidth,
        ReaderFitPreference.FitPage => FitMode.FitPage,
        ReaderFitPreference.Original => FitMode.Original,
        _ => FitMode.FitHeight
    };

    private static ReaderFitPreference FromLayoutFitMode(FitMode mode) => mode switch
    {
        FitMode.FitWidth => ReaderFitPreference.FitWidth,
        FitMode.FitPage => ReaderFitPreference.FitPage,
        FitMode.Original => ReaderFitPreference.Original,
        _ => ReaderFitPreference.FitHeight
    };

    private static string FormatSignedPercent(double value)
    {
        int rounded = (int)Math.Round(value);
        return rounded > 0
            ? $"+{rounded.ToString(CultureInfo.InvariantCulture)}%"
            : $"{rounded.ToString(CultureInfo.InvariantCulture)}%";
    }

    private sealed record ChapterPageContext(IPageProvider Provider, IReadOnlyList<PageEntry> Pages);
}

/// <summary>
/// Describes a paged Reader spread transition direction and target page index.
/// </summary>
public readonly record struct PageTurnTransitionInfo(float DirectionSign, int TargetPageIndex);
