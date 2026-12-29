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
public sealed class ReaderCanvas : Control
{
    private const double DoublePageGutter = 6.0;
    private const double DragThreshold = 6.0;
    private const double WebtoonWheelStep = 110.0;
    private const double PanWheelStep = 90.0;
    private const double TopHudHoverZone = 88.0;
    private const double BottomHudHoverZone = 96.0;
    private const double FallbackPageWidth = 900.0;
    private const double FallbackPageHeight = 1350.0;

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

    public ReaderCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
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
        WebtoonLayoutMetrics metrics = WebtoonLayoutCalculator.BuildMetrics(dimensions, stripWidth, WebtoonOptions);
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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AttachViewModel(null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ClampPanOffset();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        Rect bounds = new(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        SKColor background = ResolveBackgroundColor();
        SKColor placeholder = ResolvePlaceholderColor();

        if (_viewModel is null)
        {
            context.Custom(new ReaderDrawOperation(bounds, background, placeholder, [], colorMatrix: null));
            return;
        }

        List<PageDrawCommand> commands = _viewModel.ReadingMode == ReadingMode.Webtoon
            ? BuildWebtoonCommands(_viewModel, bounds)
            : BuildPagedCommands(_viewModel, bounds);

        context.Custom(new ReaderDrawOperation(bounds, background, placeholder, commands, _viewModel.ColorFilterMatrix));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (_viewModel is null)
        {
            return;
        }

        double deltaY = e.Delta.Y;
        if (Math.Abs(deltaY) < 0.001)
        {
            return;
        }

        e.Handled = true;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            double zoomMultiplier = deltaY > 0 ? 1.15 : 1.0 / 1.15;
            double oldZoom = _viewModel.ZoomFactor;
            double newZoom = _viewModel.SetZoomFactor(oldZoom * zoomMultiplier);
            if (Math.Abs(newZoom - oldZoom) > 0.0001)
            {
                double ratio = newZoom / oldZoom;
                Point cursor = e.GetPosition(this);
                Vector centerOffset = new(cursor.X - (Bounds.Width * 0.5), cursor.Y - (Bounds.Height * 0.5));
                _panOffset = new Vector(
                    (_panOffset.X * ratio) - (centerOffset.X * (ratio - 1.0)),
                    (_panOffset.Y * ratio) - (centerOffset.Y * (ratio - 1.0)));

                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    _webtoonScrollY = Math.Max(0.0, ((_webtoonScrollY + cursor.Y) * ratio) - cursor.Y);
                }

                ClampPanOffset();
                InvalidateVisual();
            }

            return;
        }

        if (_viewModel.ReadingMode == ReadingMode.Webtoon)
        {
            ScrollWebtoonBy(-deltaY * WebtoonWheelStep);
            return;
        }

        if (_viewModel.ZoomFactor > 1.01 && _lastContentHeight > Bounds.Height + 1.0)
        {
            _panOffset = new Vector(_panOffset.X, _panOffset.Y + (deltaY * PanWheelStep));
            ClampPanOffset();
            InvalidateVisual();
            return;
        }

        if (deltaY < 0)
        {
            _viewModel.NextPageCommand.Execute(null);
        }
        else
        {
            _viewModel.PreviousPageCommand.Execute(null);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        if (_viewModel is null)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        double ratioX = Bounds.Width > 0 ? point.Position.X / Bounds.Width : 0.5;
        bool isCenterZone = ratioX is >= 0.30 and <= 0.70;

        // Restrict double-click zoom reset strictly to the center zone so rapid consecutive clicks
        // on the left/right page-turn zones are never swallowed as double-clicks.
        if (e.ClickCount >= 2 && isCenterZone)
        {
            _suppressNextClick = true;
            _isPointerPressed = false;
            _isDragging = false;
            _panOffset = default;
            _viewModel.ResetZoomCommand.Execute(null);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _suppressNextClick = false;
        _isPointerPressed = true;
        _isDragging = false;
        _pressPosition = point.Position;
        _lastDragPosition = point.Position;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isPointerPressed = false;
        _isDragging = false;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point current = e.GetPosition(this);

        if (_isPointerPressed)
        {
            Vector totalDelta = current - _pressPosition;
            if (!_isDragging && double.Hypot(totalDelta.X, totalDelta.Y) >= DragThreshold)
            {
                _isDragging = true;
            }

            if (_isDragging && _viewModel is not null)
            {
                Vector step = current - _lastDragPosition;
                if (_viewModel.ReadingMode == ReadingMode.Webtoon)
                {
                    _panOffset = new Vector(_panOffset.X + step.X, 0.0);
                    double maxScroll = Math.Max(0.0, _lastWebtoonTotalHeight - Bounds.Height);
                    _webtoonScrollY = Math.Clamp(_webtoonScrollY - step.Y, 0.0, maxScroll);
                }
                else
                {
                    _panOffset = new Vector(_panOffset.X + step.X, _panOffset.Y + step.Y);
                }

                ClampPanOffset();
                InvalidateVisual();
            }

            _lastDragPosition = current;
            return;
        }

        if (Bounds.Height > 0 && (current.Y <= TopHudHoverZone || current.Y >= Bounds.Height - BottomHudHoverZone))
        {
            EdgeRevealRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_isPointerPressed)
        {
            return;
        }

        _isPointerPressed = false;
        e.Pointer.Capture(null);

        bool wasDragging = _isDragging;
        _isDragging = false;

        if (wasDragging || _suppressNextClick || _viewModel is null || Bounds.Width <= 0)
        {
            _suppressNextClick = false;
            return;
        }

        Point release = e.GetPosition(this);
        double ratioX = release.X / Bounds.Width;

        if (_viewModel.IsSettingsOpen)
        {
            _viewModel.CloseSettingsCommand.Execute(null);
            return;
        }

        if (ratioX < 0.30)
        {
            _viewModel.HandleLeftZoneClick();
        }
        else if (ratioX > 0.70)
        {
            _viewModel.HandleRightZoneClick();
        }
        else
        {
            _viewModel.ToggleHudCommand.Execute(null);
        }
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
            _viewModel.WebtoonScrollToPageRequested -= OnWebtoonScrollToPageRequested;
        }

        _viewModel = viewModel;
        _panOffset = default;
        _webtoonScrollY = 0.0;

        if (_viewModel is not null)
        {
            _viewModel.RenderInvalidated += OnViewModelRenderInvalidated;
            _viewModel.NavigationResetRequested += OnViewModelNavigationResetRequested;
            _viewModel.WebtoonScrollToPageRequested += OnWebtoonScrollToPageRequested;
        }

        InvalidateVisual();
    }

    private void OnViewModelRenderInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    private void OnViewModelNavigationResetRequested(object? sender, EventArgs e)
    {
        _panOffset = default;
        InvalidateVisual();
    }

    private void OnWebtoonScrollToPageRequested(object? sender, int pageIndex) =>
        ScrollToWebtoonPage(pageIndex);

    private List<PageDrawCommand> BuildPagedCommands(ReaderViewModel vm, Rect bounds)
    {
        SpreadSlot? spread = vm.CurrentSpread;
        if (spread is null || spread.DisplayPageIndices.Count == 0)
        {
            _lastContentWidth = 0;
            _lastContentHeight = 0;
            return [];
        }

        bool autoCrop = vm.AutoCropWhiteMargins;

        if (spread.DisplayPageIndices.Count == 1)
        {
            int pageIndex = spread.DisplayPageIndices[0];
            PageLease<DecodedPage>? lease = vm.TryAcquireRenderLease(pageIndex);
            (double naturalW, double naturalH) = ResolvePageDimensions(vm, pageIndex, lease, autoCrop);

            FittedDimensions fitted = ViewportCalculator.CalculateFit(
                naturalW,
                naturalH,
                bounds.Width,
                bounds.Height,
                vm.FitMode,
                vm.ZoomFactor);

            _lastContentWidth = fitted.Width;
            _lastContentHeight = fitted.Height;
            ClampPanOffset();

            double x = ((bounds.Width - fitted.Width) * 0.5) + _panOffset.X;
            double y = ((bounds.Height - fitted.Height) * 0.5) + _panOffset.Y;
            SKRect dest = new((float)x, (float)y, (float)(x + fitted.Width), (float)(y + fitted.Height));

            if (lease is not null)
            {
                SKRect src = GetEffectiveSourceRect(lease.Page, autoCrop);
                return [new PageDrawCommand(lease, src, dest)];
            }

            return [new PageDrawCommand(null, SKRect.Empty, dest)];
        }

        // Double-page spread (DisplayPageIndices already ordered for RTL/LTR by SpreadLayoutEngine).
        int leftIndex = spread.DisplayPageIndices[0];
        int rightIndex = spread.DisplayPageIndices[1];

        PageLease<DecodedPage>? leftLease = vm.TryAcquireRenderLease(leftIndex);
        PageLease<DecodedPage>? rightLease = vm.TryAcquireRenderLease(rightIndex);

        (double leftW, double leftH) = ResolvePageDimensions(vm, leftIndex, leftLease, autoCrop);
        (double rightW, double rightH) = ResolvePageDimensions(vm, rightIndex, rightLease, autoCrop);

        double referenceH = Math.Max(leftH, rightH);
        double normLeftW = leftW * (referenceH / leftH);
        double normRightW = rightW * (referenceH / rightH);
        double combinedW = normLeftW + normRightW;

        double availableWidth = Math.Max(1.0, bounds.Width - DoublePageGutter);
        FittedDimensions spreadFit = ViewportCalculator.CalculateFit(
            combinedW,
            referenceH,
            availableWidth,
            bounds.Height,
            vm.FitMode,
            vm.ZoomFactor);

        double drawLeftW = normLeftW * spreadFit.EffectiveScale;
        double drawRightW = normRightW * spreadFit.EffectiveScale;
        double drawH = spreadFit.Height;
        double totalDrawW = drawLeftW + DoublePageGutter + drawRightW;

        _lastContentWidth = totalDrawW;
        _lastContentHeight = drawH;
        ClampPanOffset();

        double originX = ((bounds.Width - totalDrawW) * 0.5) + _panOffset.X;
        double originY = ((bounds.Height - drawH) * 0.5) + _panOffset.Y;

        SKRect leftDest = new((float)originX, (float)originY, (float)(originX + drawLeftW), (float)(originY + drawH));
        double rightX = originX + drawLeftW + DoublePageGutter;
        SKRect rightDest = new((float)rightX, (float)originY, (float)(rightX + drawRightW), (float)(originY + drawH));

        var commands = new List<PageDrawCommand>(2)
        {
            leftLease is not null
                ? new PageDrawCommand(leftLease, GetEffectiveSourceRect(leftLease.Page, autoCrop), leftDest)
                : new PageDrawCommand(null, SKRect.Empty, leftDest),
            rightLease is not null
                ? new PageDrawCommand(rightLease, GetEffectiveSourceRect(rightLease.Page, autoCrop), rightDest)
                : new PageDrawCommand(null, SKRect.Empty, rightDest)
        };

        return commands;
    }

    private List<PageDrawCommand> BuildWebtoonCommands(ReaderViewModel vm, Rect bounds)
    {
        bool autoCrop = vm.AutoCropWhiteMargins;
        IReadOnlyList<PageDimensions> dimensions = vm.GetAllPageDimensions();
        if (dimensions.Count == 0)
        {
            _lastContentWidth = 0;
            _lastContentHeight = 0;
            _lastWebtoonTotalHeight = 0;
            return [];
        }

        double stripWidth = ComputeWebtoonStripWidth(bounds.Width, vm.FitMode, vm.ZoomFactor);
        WebtoonLayoutMetrics metrics = WebtoonLayoutCalculator.BuildMetrics(dimensions, stripWidth, WebtoonOptions);

        _lastContentWidth = stripWidth;
        _lastContentHeight = metrics.TotalHeight;
        _lastWebtoonTotalHeight = metrics.TotalHeight;

        double maxScroll = Math.Max(0.0, metrics.TotalHeight - bounds.Height);
        _webtoonScrollY = Math.Clamp(_webtoonScrollY, 0.0, maxScroll);
        ClampPanOffset();

        WebtoonViewportRange range = WebtoonLayoutCalculator.GetVisibleRange(
            metrics,
            _webtoonScrollY,
            bounds.Height,
            bufferPixels: bounds.Height);

        if (!range.HasVisiblePages)
        {
            return [];
        }

        vm.NotifyWebtoonViewport(range.AnchorPageIndex, range.FirstBufferedPageIndex, range.LastBufferedPageIndex);

        var commands = new List<PageDrawCommand>(8);
        double pageX = ((bounds.Width - stripWidth) * 0.5) + _panOffset.X;

        for (int pageIndex = range.FirstVisiblePageIndex; pageIndex <= range.LastVisiblePageIndex; pageIndex++)
        {
            WebtoonPageMetrics pageMetric = metrics.Pages[pageIndex];
            double pageTop = pageMetric.TopY - _webtoonScrollY;
            PageLease<DecodedPage>? lease = vm.TryAcquireRenderLease(pageIndex);

            if (lease is null)
            {
                SKRect placeholderRect = new(
                    (float)pageX,
                    (float)pageTop,
                    (float)(pageX + pageMetric.Width),
                    (float)(pageTop + pageMetric.Height));
                commands.Add(new PageDrawCommand(null, SKRect.Empty, placeholderRect));
                continue;
            }

            SKRect effectiveSrc = GetEffectiveSourceRect(lease.Page, autoCrop);

            if (pageMetric.Tiles.Count <= 1)
            {
                SKRect dest = new(
                    (float)pageX,
                    (float)pageTop,
                    (float)(pageX + pageMetric.Width),
                    (float)(pageTop + pageMetric.Height));
                commands.Add(new PageDrawCommand(lease, effectiveSrc, dest));
                continue;
            }

            // GPU-safe tiled rendering for very tall webtoon strips (> 4096px), respecting Auto-Crop bounds.
            bool consumedPrimaryLease = false;
            float srcScaleY = effectiveSrc.Height / Math.Max(1f, lease.Page.Height);
            foreach (ImageTileSlice tile in pageMetric.Tiles)
            {
                double tileTop = pageTop + tile.DisplayOffsetY;
                double tileBottom = tileTop + tile.DisplayHeight;
                if (tileBottom < 0 || tileTop > bounds.Height)
                {
                    continue;
                }

                PageLease<DecodedPage> tileLease = consumedPrimaryLease
                    ? lease.AcquireDuplicate()
                    : lease;
                consumedPrimaryLease = true;

                float tileSrcTop = effectiveSrc.Top + (tile.SourceY * srcScaleY);
                float tileSrcBottom = Math.Min(effectiveSrc.Bottom, tileSrcTop + (tile.SourceHeight * srcScaleY));
                SKRect src = new(effectiveSrc.Left, tileSrcTop, effectiveSrc.Right, Math.Max(tileSrcTop + 1f, tileSrcBottom));
                SKRect dest = new(
                    (float)pageX,
                    (float)tileTop,
                    (float)(pageX + pageMetric.Width),
                    (float)tileBottom);
                commands.Add(new PageDrawCommand(tileLease, src, dest));
            }

            if (!consumedPrimaryLease)
            {
                lease.Dispose();
            }
        }

        return commands;
    }

    private static double ComputeWebtoonStripWidth(double viewportWidth, FitMode fitMode, double zoomFactor)
    {
        double baseWidth = fitMode switch
        {
            FitMode.FitWidth => viewportWidth,
            FitMode.FitHeight => Math.Min(viewportWidth, 860.0),
            FitMode.Original => Math.Min(viewportWidth, 1080.0),
            _ => Math.Min(viewportWidth, 940.0)
        };

        return Math.Max(120.0, baseWidth * zoomFactor);
    }

    private static SKRect GetEffectiveSourceRect(DecodedPage page, bool autoCrop) =>
        autoCrop ? page.ContentCropRect : new SKRect(0, 0, page.Width, page.Height);

    private static (double Width, double Height) ResolvePageDimensions(
        ReaderViewModel vm,
        int pageIndex,
        PageLease<DecodedPage>? lease,
        bool autoCrop)
    {
        if (lease is not null)
        {
            SKRect src = GetEffectiveSourceRect(lease.Page, autoCrop);
            return (Math.Max(1.0, src.Width), Math.Max(1.0, src.Height));
        }

        PageDimensions known = vm.GetKnownPageDimensions(pageIndex);
        return known.IsKnown
            ? (known.Width, known.Height)
            : (FallbackPageWidth, FallbackPageHeight);
    }

    private void ClampPanOffset()
    {
        double maxPanX = Math.Max(0.0, (_lastContentWidth - Bounds.Width) * 0.5);
        double maxPanY = _viewModel?.ReadingMode == ReadingMode.Webtoon
            ? 0.0
            : Math.Max(0.0, (_lastContentHeight - Bounds.Height) * 0.5);

        _panOffset = new Vector(
            Math.Clamp(_panOffset.X, -maxPanX, maxPanX),
            Math.Clamp(_panOffset.Y, -maxPanY, maxPanY));
    }

    private SKColor ResolveBackgroundColor()
    {
        ReaderBackgroundTone tone = _viewModel?.BackgroundTone ?? ReaderBackgroundTone.Theme;
        string resourceKey = tone switch
        {
            ReaderBackgroundTone.Dark => "Color.Reader.Canvas.Dark",
            ReaderBackgroundTone.PureBlack => "Color.Reader.Canvas.PureBlack",
            _ => "Color.Canvas.Base"
        };

        return TryResolveThemeColor(resourceKey, new SKColor(17, 19, 24));
    }

    private SKColor ResolvePlaceholderColor() =>
        TryResolveThemeColor("Color.Reader.PagePlaceholder", new SKColor(30, 34, 45));

    private SKColor TryResolveThemeColor(string key, SKColor fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is Color color)
        {
            return new SKColor(color.R, color.G, color.B, color.A);
        }

        return fallback;
    }

    private readonly record struct PageDrawCommand(
        PageLease<DecodedPage>? Lease,
        SKRect SourceRect,
        SKRect DestRect);

    private sealed class ReaderDrawOperation : ICustomDrawOperation
    {
        private static readonly SKSamplingOptions HighQualitySampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

        private readonly SKColor _backgroundColor;
        private readonly SKColor _placeholderColor;
        private readonly List<PageDrawCommand> _commands;
        private readonly float[]? _colorMatrix;
        private int _disposed;

        public ReaderDrawOperation(
            Rect bounds,
            SKColor backgroundColor,
            SKColor placeholderColor,
            List<PageDrawCommand> commands,
            float[]? colorMatrix)
        {
            Bounds = bounds;
            _backgroundColor = backgroundColor;
            _placeholderColor = placeholderColor;
            _commands = commands;
            _colorMatrix = colorMatrix;
        }

        public Rect Bounds { get; }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            canvas.Save();
            try
            {
                SKRect clipRect = new(0, 0, (float)Bounds.Width, (float)Bounds.Height);
                canvas.ClipRect(clipRect);

                using (var bgPaint = new SKPaint { Color = _backgroundColor, Style = SKPaintStyle.Fill })
                {
                    canvas.DrawRect(clipRect, bgPaint);
                }

                SKPaint? placeholderPaint = null;
                SKColorFilter? colorFilter = _colorMatrix is not null
                    ? SKColorFilter.CreateColorMatrix(_colorMatrix)
                    : null;
                SKPaint? imagePaint = colorFilter is not null
                    ? new SKPaint { ColorFilter = colorFilter }
                    : null;

                try
                {
                    foreach (PageDrawCommand command in _commands)
                    {
                        if (command.Lease is null || command.Lease.IsDisposed)
                        {
                            placeholderPaint ??= new SKPaint
                            {
                                Color = _placeholderColor,
                                Style = SKPaintStyle.Fill,
                                IsAntialias = true
                            };
                            canvas.DrawRoundRect(command.DestRect, 8f, 8f, placeholderPaint);
                            continue;
                        }

                        canvas.DrawImage(
                            command.Lease.Page.Image,
                            command.SourceRect,
                            command.DestRect,
                            HighQualitySampling,
                            imagePaint);
                    }
                }
                finally
                {
                    imagePaint?.Dispose();
                    colorFilter?.Dispose();
                    placeholderPaint?.Dispose();
                }
            }
            finally
            {
                canvas.Restore();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            foreach (PageDrawCommand command in _commands)
            {
                command.Lease?.Dispose();
            }

            _commands.Clear();
        }
    }
}
