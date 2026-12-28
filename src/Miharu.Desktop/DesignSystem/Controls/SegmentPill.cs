using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;
using Avalonia.Threading;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Segmented capsule control with a monochrome 120Hz sliding glass thumb hosted in a
/// <see cref="Canvas"/> layer driven by concrete <see cref="Canvas.LeftProperty"/> and
/// <see cref="Layoutable.WidthProperty"/> <see cref="DoubleTransition"/>s.
/// </summary>
[TemplatePart("PART_SlidingThumb", typeof(Border))]
[TemplatePart("PART_ItemsHost", typeof(StackPanel))]
public sealed class SegmentPill : TemplatedControl
{
    private static readonly TimeSpan ThumbSlideDuration = TimeSpan.FromMilliseconds(200);

    private readonly AvaloniaList<Control> _segments = [];
    private readonly List<Control> _subscribedSegments = [];

    private Border? _slidingThumb;
    private StackPanel? _itemsHost;
    private Control? _lastActiveSegment;
    private bool _hasSnappedInitialThumb;
    private bool _pendingUpdate;
    private bool _pendingAllowAnimation;
    private Transitions? _thumbTransitions;

    public SegmentPill()
    {
        _segments.CollectionChanged += OnSegmentsCollectionChanged;
    }

    /// <summary>
    /// Gets the child segment buttons hosted inside this pill.
    /// </summary>
    [Content]
    public AvaloniaList<Control> Segments => _segments;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        DetachHost();

        _slidingThumb = e.NameScope.Find<Border>("PART_SlidingThumb");
        _itemsHost = e.NameScope.Find<StackPanel>("PART_ItemsHost");
        _hasSnappedInitialThumb = false;
        _lastActiveSegment = null;

        if (_itemsHost is not null)
        {
            _itemsHost.LayoutUpdated += OnItemsHostLayoutUpdated;
            SyncHostChildren();
        }

        ScheduleThumbUpdate(allowAnimation: false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _hasSnappedInitialThumb = false;
        _lastActiveSegment = null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _hasSnappedInitialThumb = false;
        ScheduleThumbUpdate(allowAnimation: false);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty)
        {
            if (!IsVisible)
            {
                _hasSnappedInitialThumb = false;
                _lastActiveSegment = null;
            }
            else
            {
                ScheduleThumbUpdate(allowAnimation: false);
            }
        }
    }

    private void DetachHost()
    {
        UnsubscribeAllSegments();

        if (_itemsHost is not null)
        {
            _itemsHost.LayoutUpdated -= OnItemsHostLayoutUpdated;
            _itemsHost.Children.Clear();
            _itemsHost = null;
        }
    }

    private void OnSegmentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncHostChildren();
        ScheduleThumbUpdate(allowAnimation: false);
    }

    private void SyncHostChildren()
    {
        if (_itemsHost is null)
        {
            return;
        }

        UnsubscribeAllSegments();
        _itemsHost.Children.Clear();

        foreach (Control segment in _segments)
        {
            _itemsHost.Children.Add(segment);
            SubscribeSegment(segment);
        }
    }

    private void SubscribeSegment(Control segment)
    {
        segment.Classes.CollectionChanged += OnSegmentClassesChanged;
        segment.PropertyChanged += OnSegmentPropertyChanged;
        _subscribedSegments.Add(segment);
    }

    private void UnsubscribeAllSegments()
    {
        foreach (Control segment in _subscribedSegments)
        {
            segment.Classes.CollectionChanged -= OnSegmentClassesChanged;
            segment.PropertyChanged -= OnSegmentPropertyChanged;
        }

        _subscribedSegments.Clear();
    }

    private void OnSegmentClassesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Coalesce deselection + selection class updates from the same binding pass so
        // _lastActiveSegment is preserved and the thumb glides smoothly from old -> new.
        ScheduleThumbUpdate(allowAnimation: true);
    }

    private void OnSegmentPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty || e.Property == IsVisibleProperty)
        {
            ScheduleThumbUpdate(allowAnimation: false);
        }
    }

    private void OnItemsHostLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            _hasSnappedInitialThumb = false;
            _lastActiveSegment = null;
            return;
        }

        if (!_hasSnappedInitialThumb)
        {
            UpdateThumb(allowAnimation: false);
        }
    }

    private void ScheduleThumbUpdate(bool allowAnimation)
    {
        if (allowAnimation)
        {
            _pendingAllowAnimation = true;
        }

        if (_pendingUpdate)
        {
            return;
        }

        _pendingUpdate = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                bool animate = _pendingAllowAnimation;
                _pendingUpdate = false;
                _pendingAllowAnimation = false;
                UpdateThumb(animate);
            },
            DispatcherPriority.Render);
    }

    private void UpdateThumb(bool allowAnimation)
    {
        if (_slidingThumb is null || _itemsHost is null)
        {
            return;
        }

        if (!IsEffectivelyVisible)
        {
            _hasSnappedInitialThumb = false;
            _lastActiveSegment = null;
            return;
        }

        Control? activeSegment = FindActiveSegment();
        if (activeSegment is null || !activeSegment.IsVisible)
        {
            _slidingThumb.Opacity = 0.0;
            _lastActiveSegment = null;
            return;
        }

        Rect bounds = activeSegment.Bounds;
        if (!double.IsFinite(bounds.Width) ||
            !double.IsFinite(bounds.Height) ||
            !double.IsFinite(bounds.X) ||
            bounds.Width <= 0.5 ||
            bounds.Height <= 0.5)
        {
            _hasSnappedInitialThumb = false;
            return;
        }

        // Once the initial non-zero snap has completed, keep transitions attached on all
        // subsequent updates (including Bounds changes triggered by active FontWeight shifts)
        // so an in-flight 120Hz slide is never cancelled mid-animation.
        bool useTransitions = _hasSnappedInitialThumb &&
                              (allowAnimation || ReferenceEquals(activeSegment, _lastActiveSegment));

        ApplyThumbGeometry(bounds.X, bounds.Y, bounds.Width, bounds.Height, useTransitions);

        _lastActiveSegment = activeSegment;
        _hasSnappedInitialThumb = true;
    }

    private Control? FindActiveSegment()
    {
        foreach (Control segment in _segments)
        {
            if (segment.Classes.Contains("active"))
            {
                return segment;
            }
        }

        return null;
    }

    private void ApplyThumbGeometry(double targetX, double targetY, double targetWidth, double targetHeight, bool animate)
    {
        if (_slidingThumb is null)
        {
            return;
        }

        if (animate)
        {
            _thumbTransitions ??=
            [
                new DoubleTransition
                {
                    Property = Canvas.LeftProperty,
                    Duration = ThumbSlideDuration,
                    Easing = new CubicEaseOut()
                },
                new DoubleTransition
                {
                    Property = WidthProperty,
                    Duration = ThumbSlideDuration,
                    Easing = new CubicEaseOut()
                }
            ];

            if (!ReferenceEquals(_slidingThumb.Transitions, _thumbTransitions))
            {
                _slidingThumb.Transitions = _thumbTransitions;
            }
        }
        else if (_slidingThumb.Transitions is not null)
        {
            _slidingThumb.Transitions = null;
        }

        Canvas.SetLeft(_slidingThumb, targetX);
        Canvas.SetTop(_slidingThumb, targetY);
        _slidingThumb.Width = targetWidth;
        if (double.IsFinite(targetHeight) && targetHeight > 0.5)
        {
            _slidingThumb.Height = targetHeight;
        }

        _slidingThumb.Opacity = 1.0;
    }
}
