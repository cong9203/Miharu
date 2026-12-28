using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Non-interactive single-layer <see cref="Visual.BackdropEffect"/> (<see cref="BlurEffect"/>)
/// backdrop positioned behind pinned floating headers inside unified <see cref="GlassSurface"/> cards.
/// Remains completely transparent with zero live GPU blur (<see cref="Visual.BackdropEffect"/> =
/// <see langword="null"/>) when scrolled at the top (<see cref="IsScrolled"/> is <see langword="false"/>),
/// and reuses a single <see cref="BlurEffect"/> instance clipped strictly to the header region when
/// content scrolls underneath so virtualized 120Hz scrolling stays smooth with zero per-frame allocations.
/// </summary>
public partial class HeaderBlurBackdrop : Border
{
    private static readonly Transitions OpacityFadeTransitions =
    [
        new DoubleTransition
        {
            Property = OpacityProperty,
            Duration = TimeSpan.FromMilliseconds(140),
            Easing = new CubicEaseOut()
        }
    ];

    private bool _isSubscribed;
    private bool _hasValidBounds;
    private bool? _appliedBlurActive;
    private bool? _appliedScrolled;
    private bool? _appliedGlassEnabled;
    private double _appliedRadius = double.NaN;
    private BlurEffect? _cachedBlurEffect;

    static HeaderBlurBackdrop()
    {
        BlurRadiusProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        IsScrolledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        TintBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop(forceBrushRefresh: true));
        FallbackBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop(forceBrushRefresh: true));
        IsVisibleProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        BoundsProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.OnBoundsChanged());
    }

    public HeaderBlurBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout;
        BackdropEffect = null;
        Background = Brushes.Transparent;
        Opacity = 0.0;
        Transitions = OpacityFadeTransitions;
    }

    /// <summary>
    /// Gets or sets the Gaussian blur radius in DIPs when scrolled and live blur is active.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 20.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Gets or sets whether the underlying <see cref="ScrollViewer"/> has scrolled past the top edge.
    /// When <see langword="false"/>, the header backdrop is completely transparent and live blur is disabled.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsScrolled { get; set; }

    /// <summary>
    /// Controls whether live backdrop blur is active (tracks global glass transparency).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlassTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets or sets the light translucent tint brush layered over the backdrop blur.
    /// </summary>
    [GeneratedStyledProperty]
    public partial IBrush? TintBrush { get; set; }

    /// <summary>
    /// Gets or sets the opaque fallback brush used when glass transparency is disabled.
    /// </summary>
    [GeneratedStyledProperty]
    public partial IBrush? FallbackBrush { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            GlassSurface.StartupDeferralChanged += OnGlassDeferralChanged;
            GlassSurface.TransitionBlurPausedChanged += OnGlassDeferralChanged;
        }

        _hasValidBounds = HasValidBounds();
        UpdateBackdrop(forceBrushRefresh: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            GlassSurface.StartupDeferralChanged -= OnGlassDeferralChanged;
            GlassSurface.TransitionBlurPausedChanged -= OnGlassDeferralChanged;
        }

        _hasValidBounds = false;
        _appliedBlurActive = null;
        _appliedScrolled = null;
        _appliedGlassEnabled = null;
        _appliedRadius = double.NaN;
        BackdropEffect = null;
        Background = Brushes.Transparent;
        Opacity = 0.0;
    }

    private void OnGlassDeferralChanged(object? sender, EventArgs e) => UpdateBackdrop();

    private void OnBoundsChanged()
    {
        bool hasValidBounds = HasValidBounds();
        if (hasValidBounds != _hasValidBounds)
        {
            _hasValidBounds = hasValidBounds;
            UpdateBackdrop();
        }
    }

    private bool HasValidBounds() =>
        double.IsFinite(Bounds.Width) &&
        double.IsFinite(Bounds.Height) &&
        Bounds.Width > 0 &&
        Bounds.Height > 0;

    private void UpdateBackdrop(bool forceBrushRefresh = false)
    {
        bool scrolled = IsScrolled && IsVisible && HasValidBounds();
        bool glassEnabled = IsGlassTransparencyEnabled && !GlassSurface.IsStartupGlassDeferred;
        bool liveBlurActive = scrolled &&
                              glassEnabled &&
                              !GlassSurface.IsTransitionBlurPaused &&
                              double.IsFinite(BlurRadius) &&
                              BlurRadius > 0.01;

        double effectiveRadius = liveBlurActive ? BlurRadius : 0.0;

        if (!forceBrushRefresh &&
            _appliedBlurActive == liveBlurActive &&
            _appliedScrolled == scrolled &&
            _appliedGlassEnabled == glassEnabled &&
            (!liveBlurActive || Math.Abs(_appliedRadius - effectiveRadius) < 0.01))
        {
            return;
        }

        _appliedBlurActive = liveBlurActive;
        _appliedScrolled = scrolled;
        _appliedGlassEnabled = glassEnabled;
        _appliedRadius = effectiveRadius;

        if (!scrolled)
        {
            Opacity = 0.0;
            BackdropEffect = null;
            Background = Brushes.Transparent;
            return;
        }

        Opacity = 1.0;
        Background = glassEnabled
            ? (TintBrush ?? Brushes.Transparent)
            : (FallbackBrush ?? TintBrush ?? Brushes.Transparent);

        if (liveBlurActive)
        {
            if (_cachedBlurEffect is null)
            {
                _cachedBlurEffect = new BlurEffect { Radius = effectiveRadius };
            }
            else if (Math.Abs(_cachedBlurEffect.Radius - effectiveRadius) >= 0.01)
            {
                _cachedBlurEffect.Radius = effectiveRadius;
            }

            if (!ReferenceEquals(BackdropEffect, _cachedBlurEffect))
            {
                BackdropEffect = _cachedBlurEffect;
            }
        }
        else if (BackdropEffect is not null)
        {
            BackdropEffect = null;
        }
    }
}
