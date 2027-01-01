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
}
