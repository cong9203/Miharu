using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Miharu.Desktop.Views;

public partial class LibraryView : UserControl
{
    private static readonly TimeSpan DrillInDuration = TimeSpan.FromMilliseconds(170);
    private static readonly TimeSpan BackToFoldersDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TransformOperations DrillInStartTransform = TransformOperations.Parse("translateY(10px)");
    private static readonly TransformOperations BackStartTransform = TransformOperations.Parse("translateY(-8px)");
    private static readonly TransformOperations IdentityTransform = TransformOperations.Parse("translateY(0px)");

    private static readonly Transitions DrillInTransitions =
    [
        new DoubleTransition { Property = OpacityProperty, Duration = DrillInDuration, Easing = new CubicEaseOut() },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = DrillInDuration, Easing = new CubicEaseOut() }
    ];

    private static readonly Transitions BackTransitions =
    [
        new DoubleTransition { Property = OpacityProperty, Duration = BackToFoldersDuration, Easing = new CubicEaseOut() },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = BackToFoldersDuration, Easing = new CubicEaseOut() }
    ];

    private bool _hasInitializedVisibility;
    private bool _lastFolderVisible;
    private bool _lastSeriesVisible;
    private int _transitionGeneration;
    private int _scheduledResetGeneration;
    private DispatcherTimer? _resetTimer;
    private Control? _animatingTarget;

    public LibraryView()
    {
        InitializeComponent();

        if (PART_FolderScrollViewer is not null)
        {
            PART_FolderScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
            _lastFolderVisible = PART_FolderScrollViewer.IsVisible;
        }

        if (PART_SeriesScrollViewer is not null)
        {
            PART_SeriesScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
            _lastSeriesVisible = PART_SeriesScrollViewer.IsVisible;
        }

        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _hasInitializedVisibility = true;
        if (PART_FolderScrollViewer is not null)
        {
            PART_FolderScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
            PART_FolderScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }

        if (PART_SeriesScrollViewer is not null)
        {
            PART_SeriesScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
            PART_SeriesScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        ResetAnimatingTarget();
        if (PART_FolderScrollViewer is not null)
        {
            PART_FolderScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
        }

        if (PART_SeriesScrollViewer is not null)
        {
            PART_SeriesScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
        }
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        UpdateHeaderBlurState();
    }

    private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty)
        {
            return;
        }

        UpdateHeaderBlurState();

        if (!_hasInitializedVisibility || !IsEffectivelyVisible)
        {
            _lastFolderVisible = PART_FolderScrollViewer?.IsVisible ?? false;
            _lastSeriesVisible = PART_SeriesScrollViewer?.IsVisible ?? false;
            return;
        }

        bool folderVisible = PART_FolderScrollViewer?.IsVisible ?? false;
        bool seriesVisible = PART_SeriesScrollViewer?.IsVisible ?? false;

        if (seriesVisible && !_lastSeriesVisible && PART_SeriesScrollViewer is not null)
        {
            AnimateViewEntrance(PART_SeriesScrollViewer, DrillInStartTransform, DrillInTransitions, DrillInDuration);
        }
        else if (folderVisible && !_lastFolderVisible && PART_FolderScrollViewer is not null)
        {
            AnimateViewEntrance(PART_FolderScrollViewer, BackStartTransform, BackTransitions, BackToFoldersDuration);
        }

        _lastFolderVisible = folderVisible;
        _lastSeriesVisible = seriesVisible;
    }

    private void AnimateViewEntrance(
        Control target,
        TransformOperations startTransform,
        Transitions transitions,
        TimeSpan duration)
    {
        ResetAnimatingTarget();

        int generation = ++_transitionGeneration;
        _animatingTarget = target;

        target.Transitions = null;
        target.Opacity = 0.0;
        target.RenderTransform = startTransform;

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            ResetAnimatingTarget();
            return;
        }

        topLevel.RequestAnimationFrame(_ =>
        {
            if (generation != _transitionGeneration || _animatingTarget != target)
            {
                return;
            }

            target.Transitions = transitions;
            target.Opacity = 1.0;
            target.RenderTransform = IdentityTransform;

            _scheduledResetGeneration = generation;
            if (_resetTimer is null)
            {
                _resetTimer = new DispatcherTimer();
                _resetTimer.Tick += (_, _) =>
                {
                    _resetTimer?.Stop();
                    if (_scheduledResetGeneration == _transitionGeneration)
                    {
                        ResetAnimatingTarget();
                    }
                };
            }
            else
            {
                _resetTimer.Stop();
            }

            _resetTimer.Interval = duration + TimeSpan.FromMilliseconds(25);
            _resetTimer.Start();
        });
    }

    private void ResetAnimatingTarget()
    {
        _transitionGeneration++;
        _resetTimer?.Stop();

        if (_animatingTarget is { } target)
        {
            target.Transitions = null;
            target.Opacity = 1.0;
            target.RenderTransform = null;
            _animatingTarget = null;
        }
    }

    private void UpdateHeaderBlurState()
    {
        if (PART_HeaderBlur is null)
        {
            return;
        }

        bool folderScrolled = PART_FolderScrollViewer is { IsVisible: true } folder && folder.Offset.Y > 0.5;
        bool seriesScrolled = PART_SeriesScrollViewer is { IsVisible: true } series && series.Offset.Y > 0.5;
        PART_HeaderBlur.IsScrolled = folderScrolled || seriesScrolled;
    }
}
