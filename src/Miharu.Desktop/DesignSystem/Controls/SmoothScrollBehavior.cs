using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Attached 120Hz smooth mouse-wheel scrolling behavior for vertical <see cref="ScrollViewer"/>s.
/// Interpolates discrete mouse-wheel notches using frame-rate-independent exponential decay driven
/// by <see cref="TopLevel.RequestAnimationFrame"/>, while preserving native precision-touchpad
/// scrolling, Ctrl+wheel zoom gestures, nested non-scrollable pass-through, and instant manual
/// scrollbar thumb dragging.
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
        private const double DecayRate = 14.0;
        private const double SnapThreshold = 0.35;

        private readonly ScrollViewer _scrollViewer = scrollViewer;
        private TopLevel? _topLevel;
        private double _targetY;
        private TimeSpan _lastFrameTimestamp;
        private bool _isAnimating;
        private bool _isApplyingOffset;
        private bool _isAttached;

        public void Attach()
        {
            if (_isAttached)
            {
                return;
            }

            _isAttached = true;
            _scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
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
            _scrollViewer.ScrollChanged -= OnScrollChanged;
            _scrollViewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
        }

        private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (e.Handled)
            {
                return;
            }

            // Never hijack Ctrl+wheel (zoom) or horizontal / precision-touchpad scrolling.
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

            bool isHorizontal = Math.Abs(e.Delta.X) > 0.001;
            bool isFractionalTrackpad = Math.Abs(e.Delta.Y - Math.Round(e.Delta.Y)) > 0.01;
            if (isHorizontal || isFractionalTrackpad || Math.Abs(e.Delta.Y) < 0.001)
            {
                CancelAnimation();
                return;
            }

            double currentY = _scrollViewer.Offset.Y;
            if (!_isAnimating)
            {
                _targetY = currentY;
            }

            double desiredTarget = Math.Clamp(_targetY - e.Delta.Y * WheelStepDip, 0.0, maxY);

            // Allow wheel events at scroll boundaries to bubble when there is no movement left.
            if (!_isAnimating && Math.Abs(desiredTarget - currentY) < 0.5)
            {
                return;
            }

            _targetY = desiredTarget;
            e.Handled = true;
            StartAnimationIfNeeded();
        }

        private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            // Cancel smooth interpolation immediately if the user drags the scrollbar or
            // scrolls externally so we never fight manual input.
            if (!_isApplyingOffset && _isAnimating && Math.Abs(e.OffsetDelta.Y) > 0.01)
            {
                CancelAnimation();
                _targetY = _scrollViewer.Offset.Y;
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
                _isAnimating = false;
                _lastFrameTimestamp = TimeSpan.Zero;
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
            _isApplyingOffset = true;
            try
            {
                Vector current = _scrollViewer.Offset;
                _scrollViewer.Offset = new Vector(current.X, y);
            }
            finally
            {
                _isApplyingOffset = false;
            }
        }

        private void CancelAnimation()
        {
            _isAnimating = false;
            _lastFrameTimestamp = TimeSpan.Zero;
        }
    }
}
