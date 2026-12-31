using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Zero-allocation, Native AOT-safe, Zero-Theme animated skeleton placeholder driven by a
/// single shared <c>RequestAnimationFrame</c> clock. Automatically registers during
/// <see cref="Render"/> when effectively visible, unregisters on detach or invisibility,
/// and stops the clock completely when zero skeletons are visible (0% idle CPU/GPU).
/// </summary>
public partial class SkeletonBox : Control
{
    private const double PulsePeriodSeconds = 1.4;
    private const double MinOpacity = 0.42;
    private const double MaxOpacity = 1.0;

    private static readonly List<SkeletonBox> s_activeBoxes = new(64);
    private static TopLevel? s_clockTopLevel;
    private static bool s_clockRunning;
    private static long s_clockStartTimestamp;
    private static double s_currentPulseOpacity = MaxOpacity;

    private bool _isAttached;
    private bool _isRegistered;
    private IBrush? _cachedBrush;
    private double _cachedCornerRadius = -1.0;
    private double _cachedWidth = -1.0;
    private double _cachedHeight = -1.0;
    private RoundedRect _cachedRoundedRect;

    static SkeletonBox()
    {
        AffectsRender<SkeletonBox>(CornerRadiusProperty, BaseBrushProperty);
    }

    [GeneratedStyledProperty(DefaultValue = 8.0)]
    public partial double CornerRadius { get; set; }

    [GeneratedStyledProperty]
    public partial IBrush? BaseBrush { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        if (IsEffectivelyVisible)
        {
            RegisterBox(this);
        }

        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        UnregisterBox(this);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BaseBrushProperty)
        {
            _cachedBrush = null;
        }
        else if (change.Property == CornerRadiusProperty)
        {
            _cachedCornerRadius = -1.0;
        }
        else if (change.Property == IsVisibleProperty && !IsVisible)
        {
            UnregisterBox(this);
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        _cachedBrush = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!_isAttached || !IsEffectivelyVisible)
        {
            UnregisterBox(this);
            return;
        }

        // Auto-register when an ancestor ItemsControl or Panel flips IsVisible true
        // (descendant IsVisibleProperty does not fire in that case).
        if (!_isRegistered)
        {
            RegisterBox(this);
        }

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 0.5 || height <= 0.5)
        {
            return;
        }

        IBrush? brush = ResolveBrush();
        if (brush is null)
        {
            return;
        }

        double radius = Math.Clamp(CornerRadius, 0.0, Math.Min(width, height) * 0.5);
        if (Math.Abs(_cachedWidth - width) > 0.1 ||
            Math.Abs(_cachedHeight - height) > 0.1 ||
            Math.Abs(_cachedCornerRadius - radius) > 0.1)
        {
            _cachedWidth = width;
            _cachedHeight = height;
            _cachedCornerRadius = radius;
            _cachedRoundedRect = new RoundedRect(new Rect(0, 0, width, height), radius);
        }

        using (context.PushOpacity(s_currentPulseOpacity))
        {
            context.DrawRectangle(brush, null, _cachedRoundedRect);
        }
    }

    private IBrush? ResolveBrush()
    {
        if (BaseBrush is { } explicitBrush)
        {
            return explicitBrush;
        }

        if (_cachedBrush is null &&
            this.TryFindResource("Brush.Skeleton.Base", ActualThemeVariant, out object? resource) &&
            resource is IBrush foundBrush)
        {
            _cachedBrush = foundBrush;
        }

        return _cachedBrush;
    }

    private static void RegisterBox(SkeletonBox box)
    {
        if (box._isRegistered || !box._isAttached)
        {
            return;
        }

        box._isRegistered = true;
        s_activeBoxes.Add(box);
        EnsureClockRunning(box);
    }

    private static void UnregisterBox(SkeletonBox box)
    {
        if (!box._isRegistered)
        {
            return;
        }

        box._isRegistered = false;
        s_activeBoxes.Remove(box);
        if (s_activeBoxes.Count == 0)
        {
            StopClock();
        }
    }

    private static void EnsureClockRunning(Visual source)
    {
        if (s_clockRunning)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(source);
        if (topLevel is null)
        {
            return;
        }

        s_clockTopLevel = topLevel;
        s_clockRunning = true;
        s_clockStartTimestamp = Stopwatch.GetTimestamp();
        s_clockTopLevel.RequestAnimationFrame(OnClockFrame);
    }

    private static void StopClock()
    {
        s_clockRunning = false;
        s_clockTopLevel = null;
        s_currentPulseOpacity = MaxOpacity;
    }

    private static void OnClockFrame(TimeSpan _)
    {
        if (!s_clockRunning)
        {
            return;
        }

        // Remove detached or effectively hidden boxes before pulsing.
        for (int i = s_activeBoxes.Count - 1; i >= 0; i--)
        {
            SkeletonBox box = s_activeBoxes[i];
            if (!box._isAttached || !box.IsEffectivelyVisible)
            {
                box._isRegistered = false;
                s_activeBoxes.RemoveAt(i);
            }
        }

        if (s_activeBoxes.Count == 0 || s_clockTopLevel is null)
        {
            StopClock();
            return;
        }

        double elapsed = Stopwatch.GetElapsedTime(s_clockStartTimestamp).TotalSeconds;
        double wave = 0.5 + (0.5 * Math.Cos((elapsed / PulsePeriodSeconds) * Math.PI * 2.0));
        s_currentPulseOpacity = MinOpacity + ((MaxOpacity - MinOpacity) * wave);

        TopLevel? activeTopLevel = null;
        for (int i = 0; i < s_activeBoxes.Count; i++)
        {
            SkeletonBox box = s_activeBoxes[i];
            activeTopLevel ??= TopLevel.GetTopLevel(box);
            box.InvalidateVisual();
        }

        if (activeTopLevel is null)
        {
            StopClock();
            return;
        }

        s_clockTopLevel = activeTopLevel;
        s_clockTopLevel.RequestAnimationFrame(OnClockFrame);
    }
}
