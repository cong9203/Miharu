using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Non-interactive single-layer <see cref="Visual.BackdropEffect"/> (<see cref="BlurEffect"/>)
/// backdrop positioned behind pinned floating toolbars inside unified <see cref="GlassSurface"/>
/// cards. Live blur is strictly disabled whenever hidden, startup-deferred, or global glass
/// transparency is turned off.
/// </summary>
public partial class HeaderBlurBackdrop : Border
{
    private bool _isSubscribed;
    private bool? _appliedActive;
    private double _appliedRadius = double.NaN;

    static HeaderBlurBackdrop()
    {
        BlurRadiusProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        IsVisibleProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        BoundsProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
    }

    public HeaderBlurBackdrop()
    {
        IsHitTestVisible = false;
        BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout;
    }

    /// <summary>
    /// Gets or sets the Gaussian blur radius in DIPs when live blur is active.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 14.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Controls whether live backdrop blur is active (tracks global glass transparency).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlassTransparencyEnabled { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            GlassSurface.StartupDeferralChanged += OnStartupDeferralChanged;
        }

        UpdateBlur();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            GlassSurface.StartupDeferralChanged -= OnStartupDeferralChanged;
        }

        _appliedActive = null;
        _appliedRadius = double.NaN;
        BackdropEffect = null;
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateBlur();

    private void UpdateBlur()
    {
        bool active = IsGlassTransparencyEnabled &&
                      !GlassSurface.IsStartupGlassDeferred &&
                      IsVisible &&
                      double.IsFinite(Bounds.Width) &&
                      double.IsFinite(Bounds.Height) &&
                      Bounds.Width > 0 &&
                      Bounds.Height > 0 &&
                      double.IsFinite(BlurRadius) &&
                      BlurRadius > 0.01;

        double effectiveRadius = active ? BlurRadius : 0.0;
        if (_appliedActive == active &&
            (!active || Math.Abs(_appliedRadius - effectiveRadius) < 0.01))
        {
            return;
        }

        _appliedActive = active;
        _appliedRadius = effectiveRadius;

        if (!active)
        {
            BackdropEffect = null;
            return;
        }

        BackdropEffect = new BlurEffect { Radius = effectiveRadius };
    }
}
