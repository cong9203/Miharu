using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Attached 120Hz smooth mouse-wheel scrolling behavior for vertical <see cref="ScrollViewer"/>s.
/// Interpolates vertical mouse-wheel deltas using frame-rate-independent exponential decay driven
/// by <see cref="TopLevel.RequestAnimationFrame"/>, while preserving native precision-touchpad
/// micro-scrolling, horizontal scrolling, Ctrl+wheel zoom gestures, nested non-scrollable
/// pass-through, keyboard navigation, and instant manual scrollbar dragging.
/// </summary>
public static class SmoothScrollBehavior
{
    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> States = [];

    /// <summary>
    /// Enables or disables 120Hz smooth mouse-wheel scrolling on a <see cref="ScrollViewer"/>.
    /// </summary>
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>(
            "IsEnabled",
            typeof(SmoothScrollBehavior),
            defaultValue: false);

    static SmoothScrollBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ScrollViewer element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsEnabledProperty);
    }

    public static void SetIsEnabled(ScrollViewer element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsEnabledProperty, value);
    }

    private static void OnIsEnabledChanged(ScrollViewer scrollViewer, AvaloniaPropertyChangedEventArgs e)
    {
        bool enabled = e.NewValue is true;
        if (enabled)
        {
            if (!States.TryGetValue(scrollViewer, out _))
            {
                var state = new SmoothScrollState(scrollViewer);
                States.Add(scrollViewer, state);
                state.Attach();
            }
        }
        else if (States.TryGetValue(scrollViewer, out SmoothScrollState? state))
        {
            state.Detach();
            States.Remove(scrollViewer);
        }
    }

    private sealed class SmoothScrollState(ScrollViewer scrollViewer)
    {
        private const double WheelStepDip = 104.0;
        private const double DecayRate = 11.5;
        private const double SnapThreshold = 0.25;
        private const double ExternalScrollTolerance = 2.5;
        private const double TrackpadMicroDeltaThreshold = 0.25;
        private const long RapidWheelWindowMs = 120;

        private readonly ScrollViewer _scrollViewer = scrollViewer;
        private TopLevel? _topLevel;
        private double _targetY;
        private double _lastAppliedY = double.NaN;
        private bool _hasAppliedOffset;
        private TimeSpan _lastFrameTimestamp;
        private long _lastWheelTickMs;
        private int _lastWheelDirection;
        private int _rapidWheelStreak;
        private bool _isAnimating;
        private bool _isAttached;

        public void Attach()
        {
            if (_isAttached)
            {
                return;
            }

            _isAttached = true;
            _scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
            _scrollViewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            _scrollViewer.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            _scrollViewer.ScrollChanged += OnScrollChanged;
            _scrollViewer.DetachedFromVisualTree += OnDetachedFromVisualTree;
        }

        public void Detach()
        {
            if (!_isAttached)
            {
                return;
            }

            _isAttached = false;
            CancelAnimation();
            _scrollViewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
            _scrollViewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            _scrollViewer.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            _scrollViewer.ScrollChanged -= OnScrollChanged;
            _scrollViewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
        }

        private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (e.Handled)
            {
                return;
            }

            // Never hijack Ctrl+wheel (zoom) or horizontal / micro-delta precision-touchpad scrolling.
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                CancelAnimation();
                return;
            }

            double maxY = Math.Max(0.0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
            if (maxY <= 0.5)
            {
                CancelAnimation();
                return;
            }

            double absDeltaY = Math.Abs(e.Delta.Y);
            if (Math.Abs(e.Delta.X) > 0.001 || absDeltaY < TrackpadMicroDeltaThreshold)
            {
                CancelAnimation();
                return;
            }

            double currentY = _scrollViewer.Offset.Y;
            if (!_isAnimating)
            {
                _targetY = currentY;
                _lastAppliedY = currentY;
                _hasAppliedOffset = false;
            }

            // Gentle acceleration when spinning the mouse wheel rapidly in the same direction.
            long nowMs = Environment.TickCount64;
            int direction = e.Delta.Y > 0 ? 1 : -1;
            if (direction == _lastWheelDirection && (nowMs - _lastWheelTickMs) <= RapidWheelWindowMs)
            {
                _rapidWheelStreak = Math.Min(_rapidWheelStreak + 1, 4);
            }
            else
            {
                _rapidWheelStreak = 0;
            }

            _lastWheelTickMs = nowMs;
            _lastWheelDirection = direction;

            double acceleration = 1.0 + (_rapidWheelStreak * 0.08);
            double step = e.Delta.Y * WheelStepDip * acceleration;
            double desiredTarget = Math.Clamp(_targetY - step, 0.0, maxY);

            // Allow wheel events at scroll boundaries to bubble when there is no movement left.
            if (!_isAnimating && Math.Abs(desiredTarget - currentY) < 0.5)
            {
                return;
            }

            _targetY = desiredTarget;
            e.Handled = true;
            StartAnimationIfNeeded();
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!_isAnimating)
            {
                return;
            }

            // Cancel immediately when the user grabs the scrollbar thumb or clicks the scrollbar track.
            if (e.Source is Visual visual && visual.FindAncestorOfType<ScrollBar>(includeSelf: true) is not null)
            {
                CancelAnimation();
                _targetY = _scrollViewer.Offset.Y;
            }
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (!_isAnimating)
            {
                return;
            }

            if (e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down)
            {
                CancelAnimation();
                _targetY = _scrollViewer.Offset.Y;
            }
        }

        private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            if (!_isAnimating)
            {
                return;
            }

            // ScrollChanged fires asynchronously after Offset is written, often pixel-snapped.
            // Only cancel when Offset diverges meaningfully from what our animation last applied
            // (e.g., programmatic scroll-to-top or external scrollbar interaction).
            double actualY = _scrollViewer.Offset.Y;
            if (_hasAppliedOffset && Math.Abs(actualY - _lastAppliedY) > ExternalScrollTolerance)
            {
                CancelAnimation();
                _targetY = actualY;
            }
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            CancelAnimation();
            _topLevel = null;
        }

        private void StartAnimationIfNeeded()
        {
            if (_isAnimating)
            {
                return;
            }

            _topLevel = TopLevel.GetTopLevel(_scrollViewer);
            if (_topLevel is null)
            {
                ApplyOffset(_targetY);
                return;
            }

            _isAnimating = true;
            _lastFrameTimestamp = TimeSpan.Zero;
            _topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan timestamp)
        {
            if (!_isAnimating || !_isAttached)
            {
                return;
            }

            double maxY = Math.Max(0.0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
            if (maxY <= 0.5 || !_scrollViewer.IsEffectivelyVisible)
            {
                CancelAnimation();
                return;
            }

            _targetY = Math.Clamp(_targetY, 0.0, maxY);
            double currentY = _scrollViewer.Offset.Y;

            double dt = _lastFrameTimestamp == TimeSpan.Zero
                ? 1.0 / 120.0
                : Math.Clamp((timestamp - _lastFrameTimestamp).TotalSeconds, 0.001, 0.05);
            _lastFrameTimestamp = timestamp;

            double alpha = 1.0 - Math.Exp(-DecayRate * dt);
            double nextY = currentY + (_targetY - currentY) * alpha;
            bool finished = Math.Abs(_targetY - nextY) < SnapThreshold;
            if (finished)
            {
                nextY = _targetY;
            }

            ApplyOffset(nextY);

            if (finished)
            {
                CancelAnimation();
                return;
            }

            TopLevel? topLevel = _topLevel ?? TopLevel.GetTopLevel(_scrollViewer);
            if (topLevel is null)
            {
                CancelAnimation();
                return;
            }

            _topLevel = topLevel;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void ApplyOffset(double y)
        {
            _lastAppliedY = y;
            _hasAppliedOffset = true;
            Vector current = _scrollViewer.Offset;
            _scrollViewer.Offset = new Vector(current.X, y);
        }

        private void CancelAnimation()
        {
            _isAnimating = false;
            _hasAppliedOffset = false;
            _lastAppliedY = double.NaN;
            _lastFrameTimestamp = TimeSpan.Zero;
        }
    }
}
