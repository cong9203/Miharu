using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Transformation;
using Avalonia.Metadata;
using Avalonia.Threading;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Segmented capsule control with a monochrome 120Hz sliding glass thumb that smoothly glides
/// behind the active child segment and snaps cleanly without initial slide-in on first display.
/// </summary>
[TemplatePart("PART_SlidingThumb", typeof(Border))]
[TemplatePart("PART_ItemsHost", typeof(StackPanel))]
public sealed class SegmentPill : TemplatedControl
{
    private static readonly TimeSpan ThumbSlideDuration = TimeSpan.FromMilliseconds(220);

    private readonly AvaloniaList<Control> _segments = [];
    private readonly List<Control> _subscribedSegments = [];

    private Border? _slidingThumb;
    private StackPanel? _itemsHost;
    private Control? _lastActiveSegment;
    private bool _hasSnappedInitialThumb;
    private bool _pendingLayoutUpdate;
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
        UpdateThumb(allowAnimation: true);
    }

    private void OnSegmentPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty || e.Property == IsVisibleProperty)
        {
            UpdateThumb(allowAnimation: false);
        }
    }

    private void OnItemsHostLayoutUpdated(object? sender, EventArgs e)
    {
        UpdateThumb(allowAnimation: false);
    }

    private void ScheduleThumbUpdate(bool allowAnimation)
    {
        if (_pendingLayoutUpdate)
        {
            return;
        }

        _pendingLayoutUpdate = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                _pendingLayoutUpdate = false;
                UpdateThumb(allowAnimation);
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
        if (!double.IsFinite(bounds.Width) || bounds.Width <= 0.5 || !double.IsFinite(bounds.X))
        {
            _hasSnappedInitialThumb = false;
            return;
        }

        bool animate = allowAnimation &&
                       _hasSnappedInitialThumb &&
                       _lastActiveSegment is not null &&
                       !ReferenceEquals(activeSegment, _lastActiveSegment);

        ApplyThumbGeometry(bounds.X, bounds.Width, animate);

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

    private void ApplyThumbGeometry(double targetX, double targetWidth, bool animate)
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
                    Property = WidthProperty,
                    Duration = ThumbSlideDuration,
                    Easing = new QuinticEaseOut()
                },
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty,
                    Duration = ThumbSlideDuration,
                    Easing = new QuinticEaseOut()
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

        _slidingThumb.Width = targetWidth;
        _slidingThumb.RenderTransform = TransformOperations.Parse(
            string.Create(CultureInfo.InvariantCulture, $"translateX({targetX:F2}px)"));
        _slidingThumb.Opacity = 1.0;
    }
}
