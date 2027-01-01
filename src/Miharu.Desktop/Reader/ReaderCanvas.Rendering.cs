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

public sealed partial class ReaderCanvas : Control
{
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
}
