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

        bool isWebtoon = _viewModel.ReadingMode == ReadingMode.Webtoon;
        if (isWebtoon)
        {
            CancelTransition();
            DisposeLastRenderedSlots();
            List<PageDrawCommand> webtoonCommands = BuildWebtoonCommands(_viewModel, bounds);
            context.Custom(new ReaderDrawOperation(bounds, background, placeholder, webtoonCommands, _viewModel.ColorFilterMatrix));
            return;
        }

        List<PageDrawCommand> commands = BuildPagedCommands(_viewModel, bounds);

        if (_isTransitionActive)
        {
            bool hasIncomingImage = HasAnyDecodedLease(commands);
            if (!_transitionClockStarted && hasIncomingImage)
            {
                _transitionClockStarted = true;
                _transitionStartTimestamp = Stopwatch.GetTimestamp();
                ScheduleNextTransitionFrame();
            }

            if (!_transitionClockStarted)
            {
                // Hold the outgoing page visible at full opacity until the incoming spread finishes decoding.
                List<PageDrawCommand> holdOutgoing = CloneOutgoingCommands();
                ReleaseCommands(commands);
                context.Custom(new ReaderDrawOperation(bounds, background, placeholder, holdOutgoing, _viewModel.ColorFilterMatrix));
                return;
            }

            double elapsedMs = Stopwatch.GetElapsedTime(_transitionStartTimestamp).TotalMilliseconds;
            float linear = Math.Clamp((float)(elapsedMs / TransitionDurationMs), 0f, 1f);
            float eased = 1f - MathF.Pow(1f - linear, 3f);

            if (linear >= 1f)
            {
                ReplaceLastRenderedSlots(commands);
                CancelTransition();
                context.Custom(new ReaderDrawOperation(bounds, background, placeholder, commands, _viewModel.ColorFilterMatrix));
                return;
            }

            float outgoingOffsetX = -_transitionDirectionSign * TransitionSlideDistance * eased;
            float incomingOffsetX = _transitionDirectionSign * TransitionSlideDistance * (1f - eased);
            List<PageDrawCommand> outgoingDraw = CloneOutgoingCommands();

            context.Custom(new ReaderDrawOperation(
                bounds,
                background,
                placeholder,
                commands,
                _viewModel.ColorFilterMatrix,
                outgoingDraw,
                outgoingAlpha: 1f - eased,
                outgoingOffsetX: outgoingOffsetX,
                incomingAlpha: eased,
                incomingOffsetX: incomingOffsetX));

            ScheduleNextTransitionFrame();
            return;
        }

        ReplaceLastRenderedSlots(commands);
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

    private void OnViewModelPageTurnTransitionRequested(object? sender, PageTurnTransitionInfo info)
    {
        if (_viewModel is null ||
            _viewModel.ReadingMode == ReadingMode.Webtoon ||
            _viewModel.PageTransitionMode != PageTransitionMode.Smooth ||
            _lastRenderedSlotCount == 0)
        {
            return;
        }

        CancelTransition();
        SnapshotLastRenderedIntoOutgoing();
        if (_outgoingSlotCount == 0)
        {
            return;
        }

        _isTransitionActive = true;
        _transitionArmedForNextReset = true;
        _transitionClockStarted = false;
        _transitionDirectionSign = info.DirectionSign >= 0f ? 1f : -1f;
    }

    private void OnViewModelNavigationResetRequested(object? sender, EventArgs e)
    {
        if (_transitionArmedForNextReset)
        {
            _transitionArmedForNextReset = false;
        }
        else
        {
            CancelTransition();
        }

        _panOffset = default;
        InvalidateVisual();
    }

    private void ScheduleNextTransitionFrame()
    {
        if (_transitionFrameScheduled || !_isTransitionActive)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            CancelTransition();
            return;
        }

        _transitionFrameScheduled = true;
        topLevel.RequestAnimationFrame(_ =>
        {
            _transitionFrameScheduled = false;
            if (_isTransitionActive)
            {
                InvalidateVisual();
            }
        });
    }

    private void CancelTransition()
    {
        _isTransitionActive = false;
        _transitionArmedForNextReset = false;
        _transitionClockStarted = false;
        DisposeOutgoingSlots();
    }

    private void SnapshotLastRenderedIntoOutgoing()
    {
        DisposeOutgoingSlots();
        int count = 0;

        if (_lastRenderedSlotCount >= 1 && TryDuplicateCommand(_lastRenderedSlot0, out PageDrawCommand dup0))
        {
            _outgoingSlot0 = dup0;
            count = 1;
        }

        if (_lastRenderedSlotCount >= 2 && TryDuplicateCommand(_lastRenderedSlot1, out PageDrawCommand dup1))
        {
            if (count == 0)
            {
                _outgoingSlot0 = dup1;
            }
            else
            {
                _outgoingSlot1 = dup1;
            }

            count++;
        }

        _outgoingSlotCount = count;
    }

    private List<PageDrawCommand> CloneOutgoingCommands()
    {
        var list = new List<PageDrawCommand>(_outgoingSlotCount);
        if (_outgoingSlotCount >= 1 && TryDuplicateCommand(_outgoingSlot0, out PageDrawCommand dup0))
        {
            list.Add(dup0);
        }

        if (_outgoingSlotCount >= 2 && TryDuplicateCommand(_outgoingSlot1, out PageDrawCommand dup1))
        {
            list.Add(dup1);
        }

        return list;
    }

    private void ReplaceLastRenderedSlots(List<PageDrawCommand> commands)
    {
        DisposeLastRenderedSlots();
        int count = 0;

        if (commands.Count >= 1 && TryDuplicateCommand(commands[0], out PageDrawCommand dup0))
        {
            _lastRenderedSlot0 = dup0;
            count = 1;
        }

        if (commands.Count >= 2 && TryDuplicateCommand(commands[1], out PageDrawCommand dup1))
        {
            if (count == 0)
            {
                _lastRenderedSlot0 = dup1;
            }
            else
            {
                _lastRenderedSlot1 = dup1;
            }

            count++;
        }

        _lastRenderedSlotCount = count;
    }

    private void DisposeLastRenderedSlots()
    {
        _lastRenderedSlot0.Lease?.Dispose();
        _lastRenderedSlot1.Lease?.Dispose();
        _lastRenderedSlot0 = default;
        _lastRenderedSlot1 = default;
        _lastRenderedSlotCount = 0;
    }

    private void DisposeOutgoingSlots()
    {
        _outgoingSlot0.Lease?.Dispose();
        _outgoingSlot1.Lease?.Dispose();
        _outgoingSlot0 = default;
        _outgoingSlot1 = default;
        _outgoingSlotCount = 0;
    }

    private static bool TryDuplicateCommand(PageDrawCommand source, out PageDrawCommand duplicate)
    {
        if (source.Lease is null || source.Lease.IsDisposed)
        {
            duplicate = default;
            return false;
        }

        try
        {
            duplicate = new PageDrawCommand(source.Lease.AcquireDuplicate(), source.SourceRect, source.DestRect);
            return true;
        }
        catch (ObjectDisposedException)
        {
            duplicate = default;
            return false;
        }
    }

    private static bool HasAnyDecodedLease(List<PageDrawCommand> commands)
    {
        for (int i = 0; i < commands.Count; i++)
        {
            PageLease<DecodedPage>? lease = commands[i].Lease;
            if (lease is not null && !lease.IsDisposed)
            {
                return true;
            }
        }

        return false;
    }

    private static void ReleaseCommands(List<PageDrawCommand> commands)
    {
        for (int i = 0; i < commands.Count; i++)
        {
            commands[i].Lease?.Dispose();
        }

        commands.Clear();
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
        WebtoonLayoutMetrics metrics = GetOrBuildWebtoonMetrics(dimensions, stripWidth);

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

    private WebtoonLayoutMetrics GetOrBuildWebtoonMetrics(IReadOnlyList<PageDimensions> dimensions, double stripWidth)
    {
        var hash = new HashCode();
        hash.Add(dimensions.Count);
        for (int i = 0; i < dimensions.Count; i++)
        {
            hash.Add(dimensions[i].Width);
            hash.Add(dimensions[i].Height);
        }

        int dimHash = hash.ToHashCode();
        if (_cachedWebtoonMetrics is not null &&
            _cachedWebtoonDimCount == dimensions.Count &&
            _cachedWebtoonDimHash == dimHash &&
            Math.Abs(_cachedWebtoonStripWidth - stripWidth) < 0.01)
        {
            return _cachedWebtoonMetrics;
        }

        WebtoonLayoutMetrics built = WebtoonLayoutCalculator.BuildMetrics(dimensions, stripWidth, WebtoonOptions);
        _cachedWebtoonMetrics = built;
        _cachedWebtoonStripWidth = stripWidth;
        _cachedWebtoonDimCount = dimensions.Count;
        _cachedWebtoonDimHash = dimHash;
        return built;
    }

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
        private readonly List<PageDrawCommand>? _outgoingCommands;
        private readonly float[]? _colorMatrix;
        private readonly float _outgoingAlpha;
        private readonly float _outgoingOffsetX;
        private readonly float _incomingAlpha;
        private readonly float _incomingOffsetX;
        private int _disposed;

        public ReaderDrawOperation(
            Rect bounds,
            SKColor backgroundColor,
            SKColor placeholderColor,
            List<PageDrawCommand> commands,
            float[]? colorMatrix,
            List<PageDrawCommand>? outgoingCommands = null,
            float outgoingAlpha = 0f,
            float outgoingOffsetX = 0f,
            float incomingAlpha = 1f,
            float incomingOffsetX = 0f)
        {
            Bounds = bounds;
            _backgroundColor = backgroundColor;
            _placeholderColor = placeholderColor;
            _commands = commands;
            _colorMatrix = colorMatrix;
            _outgoingCommands = outgoingCommands;
            _outgoingAlpha = outgoingAlpha;
            _outgoingOffsetX = outgoingOffsetX;
            _incomingAlpha = incomingAlpha;
            _incomingOffsetX = incomingOffsetX;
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
                canvas.Clear(_backgroundColor);

                SKColorFilter? colorFilter = _colorMatrix is not null
                    ? SKColorFilter.CreateColorMatrix(_colorMatrix)
                    : null;

                try
                {
                    if (_outgoingCommands is { Count: > 0 } && _outgoingAlpha > 0.005f)
                    {
                        DrawLayer(canvas, clipRect, _outgoingCommands, _outgoingAlpha, _outgoingOffsetX, colorFilter);
                    }

                    if (_incomingAlpha > 0.005f)
                    {
                        DrawLayer(canvas, clipRect, _commands, _incomingAlpha, _incomingOffsetX, colorFilter);
                    }
                }
                finally
                {
                    colorFilter?.Dispose();
                }
            }
            finally
            {
                canvas.Restore();
            }
        }

        private void DrawLayer(
            SKCanvas canvas,
            SKRect clipRect,
            List<PageDrawCommand> commands,
            float alpha,
            float offsetX,
            SKColorFilter? colorFilter)
        {
            if (commands.Count == 0)
            {
                return;
            }

            float clampedAlpha = Math.Clamp(alpha, 0f, 1f);
            byte alphaByte = (byte)Math.Clamp((int)MathF.Round(clampedAlpha * 255f), 0, 255);
            bool needsAlpha = alphaByte < 255;

            // Isolate ColorFilter matrix offsets inside a SaveLayer when cross-fading so alpha modulates
            // the filtered output identically even when Brightness/Contrast/Sepia/Hue shifts RGB offsets.
            bool useSaveLayer = needsAlpha && colorFilter is not null;

            canvas.Save();
            try
            {
                if (Math.Abs(offsetX) > 0.01f)
                {
                    canvas.Translate(offsetX, 0f);
                }

                using SKPaint? layerPaint = useSaveLayer
                    ? new SKPaint { Color = new SKColor(255, 255, 255, alphaByte) }
                    : null;

                if (useSaveLayer)
                {
                    var layerBounds = new SKRect(
                        clipRect.Left - offsetX,
                        clipRect.Top,
                        clipRect.Right - offsetX,
                        clipRect.Bottom);
                    canvas.SaveLayer(layerBounds, layerPaint);
                }

                SKPaint? placeholderPaint = null;
                using SKPaint? imagePaint = colorFilter is not null || needsAlpha
                    ? new SKPaint
                    {
                        Color = useSaveLayer ? SKColors.White : new SKColor(255, 255, 255, alphaByte),
                        ColorFilter = colorFilter
                    }
                    : null;

                try
                {
                    for (int i = 0; i < commands.Count; i++)
                    {
                        PageDrawCommand command = commands[i];
                        if (command.Lease is null || command.Lease.IsDisposed)
                        {
                            placeholderPaint ??= new SKPaint
                            {
                                Color = needsAlpha
                                    ? _placeholderColor.WithAlpha((byte)((_placeholderColor.Alpha * alphaByte) / 255))
                                    : _placeholderColor,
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
                    placeholderPaint?.Dispose();
                }

                if (useSaveLayer)
                {
                    canvas.Restore();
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

            for (int i = 0; i < _commands.Count; i++)
            {
                _commands[i].Lease?.Dispose();
            }

            _commands.Clear();

            if (_outgoingCommands is not null)
            {
                for (int i = 0; i < _outgoingCommands.Count; i++)
                {
                    _outgoingCommands[i].Lease?.Dispose();
                }

                _outgoingCommands.Clear();
            }
        }
    }
}
