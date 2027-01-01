using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Miharu.Core.Models;
using Miharu.Desktop.ViewModels;
using Miharu.ReadingEngine.Caching;
using Miharu.ReadingEngine.Layout;
using SkiaSharp;

namespace Miharu.Desktop.Reader;

/// <summary>
/// GPU-accelerated zero-copy SkiaSharp reader canvas rendering ref-counted <see cref="SKImage"/> pages
/// directly via <see cref="ICustomDrawOperation"/> and <see cref="ISkiaSharpApiLeaseFeature"/>.
/// Supports Single Page, Double-Page Spread (RTL/LTR), Webtoon vertical strip with GPU-safe tiling,
/// cursor-anchored zoom, drag panning, and left/center/right click zones.
/// </summary>
public sealed partial class ReaderCanvas : Control
{
    private const double DoublePageGutter = 6.0;
    private const double DragThreshold = 6.0;
    private const double WebtoonWheelStep = 110.0;
    private const double PanWheelStep = 90.0;
    private const double TopHudHoverZone = 88.0;
    private const double BottomHudHoverZone = 96.0;
    private const double FallbackPageWidth = 900.0;
    private const double FallbackPageHeight = 1350.0;
    private const double TransitionDurationMs = 155.0;
    private const float TransitionSlideDistance = 18.0f;

    private static readonly WebtoonLayoutOptions WebtoonOptions = new()
    {
        PageSpacing = 0.0,
        MaxTextureHeight = WebtoonLayoutOptions.DefaultMaxTextureHeight
    };

    private ReaderViewModel? _viewModel;
    private Vector _panOffset;
    private double _webtoonScrollY;
    private double _lastContentWidth;
    private double _lastContentHeight;
    private double _lastWebtoonTotalHeight;
    private bool _isPointerPressed;
    private bool _isDragging;
    private Point _pressPosition;
    private Point _lastDragPosition;
    private bool _suppressNextClick;

    // Pre-allocated 2-slot snapshot buffers for Smooth paged transitions (zero per-frame heap churn).
    private PageDrawCommand _lastRenderedSlot0;
    private PageDrawCommand _lastRenderedSlot1;
    private int _lastRenderedSlotCount;
    private PageDrawCommand _outgoingSlot0;
    private PageDrawCommand _outgoingSlot1;
    private int _outgoingSlotCount;
    private bool _isTransitionActive;
    private bool _transitionArmedForNextReset;
    private bool _transitionClockStarted;
    private bool _transitionFrameScheduled;
    private long _transitionStartTimestamp;
    private float _transitionDirectionSign = 1f;

    // Cached Webtoon metrics so scroll frames never re-allocate layout lists at 60-120Hz.
    private WebtoonLayoutMetrics? _cachedWebtoonMetrics;
    private double _cachedWebtoonStripWidth = -1.0;
    private int _cachedWebtoonDimCount = -1;
    private int _cachedWebtoonDimHash;

    // Cached theme colors refreshed on theme or BackgroundTone changes (avoid per-frame TryFindResource).
    private bool _cachedColorsValid;
    private ReaderBackgroundTone _cachedBackgroundTone;
    private SKColor _cachedBackgroundColor;
    private SKColor _cachedPlaceholderColor;

    public ReaderCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    /// <summary>
    /// Raised when the user moves the pointer near the top or bottom edge to reveal the HUD.
    /// </summary>
    public event EventHandler? EdgeRevealRequested;

    /// <summary>
    /// Resets manual pan offset to center.
    /// </summary>
    public void ResetPan()
    {
        _panOffset = default;
        InvalidateVisual();
    }

    /// <summary>
    /// Scrolls the webtoon strip directly to the top of <paramref name="pageIndex"/>.
    /// </summary>
    public void ScrollToWebtoonPage(int pageIndex)
    {
        if (_viewModel is null || Bounds.Width <= 0)
        {
            _webtoonScrollY = 0;
            InvalidateVisual();
            return;
        }

        IReadOnlyList<PageDimensions> dimensions = _viewModel.GetAllPageDimensions();
        if (dimensions.Count == 0)
        {
            _webtoonScrollY = 0;
            InvalidateVisual();
            return;
        }

        double stripWidth = ComputeWebtoonStripWidth(Bounds.Width, _viewModel.FitMode, _viewModel.ZoomFactor);
        WebtoonLayoutMetrics metrics = GetOrBuildWebtoonMetrics(dimensions, stripWidth);
        int clamped = Math.Clamp(pageIndex, 0, metrics.Pages.Count - 1);
        double maxScroll = Math.Max(0.0, metrics.TotalHeight - Bounds.Height);
        _webtoonScrollY = Math.Clamp(metrics.Pages[clamped].TopY, 0.0, maxScroll);
        _lastWebtoonTotalHeight = metrics.TotalHeight;
        InvalidateVisual();
    }

    /// <summary>
    /// Scrolls the webtoon strip by a relative delta in DIPs (positive scrolls down).
    /// </summary>
    public void ScrollWebtoonBy(double deltaY)
    {
        if (_viewModel is null || _viewModel.ReadingMode != ReadingMode.Webtoon)
        {
            return;
        }

        double maxScroll = Math.Max(0.0, _lastWebtoonTotalHeight - Bounds.Height);
        _webtoonScrollY = Math.Clamp(_webtoonScrollY + deltaY, 0.0, maxScroll);
        InvalidateVisual();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachViewModel(DataContext as ReaderViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        _cachedColorsValid = false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        CancelTransition();
        DisposeLastRenderedSlots();
        AttachViewModel(null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        CancelTransition();
        ClampPanOffset();
        InvalidateVisual();
    }

    private void AttachViewModel(ReaderViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            return;
        }

        if (_viewModel is not null)
        {
            _viewModel.RenderInvalidated -= OnViewModelRenderInvalidated;
            _viewModel.NavigationResetRequested -= OnViewModelNavigationResetRequested;
            _viewModel.PageTurnTransitionRequested -= OnViewModelPageTurnTransitionRequested;
            _viewModel.WebtoonScrollToPageRequested -= OnWebtoonScrollToPageRequested;
        }

        CancelTransition();
        DisposeLastRenderedSlots();
        _viewModel = viewModel;
        _panOffset = default;
        _webtoonScrollY = 0.0;

        if (_viewModel is not null)
        {
            _viewModel.RenderInvalidated += OnViewModelRenderInvalidated;
            _viewModel.NavigationResetRequested += OnViewModelNavigationResetRequested;
            _viewModel.PageTurnTransitionRequested += OnViewModelPageTurnTransitionRequested;
            _viewModel.WebtoonScrollToPageRequested += OnWebtoonScrollToPageRequested;
        }

        InvalidateVisual();
    }

    private void OnViewModelRenderInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    private void OnWebtoonScrollToPageRequested(object? sender, int pageIndex) =>
        ScrollToWebtoonPage(pageIndex);

    private SKColor ResolveBackgroundColor()
    {
        EnsureThemeColorsCached();
        return _cachedBackgroundColor;
    }

    private SKColor ResolvePlaceholderColor()
    {
        EnsureThemeColorsCached();
        return _cachedPlaceholderColor;
    }

    private void EnsureThemeColorsCached()
    {
        ReaderBackgroundTone tone = _viewModel?.BackgroundTone ?? ReaderBackgroundTone.Theme;
        if (_cachedColorsValid && _cachedBackgroundTone == tone)
        {
            return;
        }

        string resourceKey = tone switch
        {
            ReaderBackgroundTone.Dark => "Color.Reader.Canvas.Dark",
            ReaderBackgroundTone.PureBlack => "Color.Reader.Canvas.PureBlack",
            _ => "Color.Canvas.Base"
        };

        _cachedBackgroundTone = tone;
        _cachedBackgroundColor = TryResolveThemeColor(resourceKey, new SKColor(17, 19, 24));
        _cachedPlaceholderColor = TryResolveThemeColor("Color.Reader.PagePlaceholder", new SKColor(30, 34, 45));
        _cachedColorsValid = true;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        _cachedColorsValid = false;
        InvalidateVisual();
    }

    private SKColor TryResolveThemeColor(string key, SKColor fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is Color color)
        {
            return new SKColor(color.R, color.G, color.B, color.A);
        }

        return fallback;
    }
}
