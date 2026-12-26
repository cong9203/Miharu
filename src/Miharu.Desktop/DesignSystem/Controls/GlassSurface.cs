using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Internal Floating Glass surface container backed by native Avalonia 12.2
/// <see cref="Visual.BackdropEffect"/> (<see cref="BlurEffect"/>) with explicit rounded-rect
/// geometry clipping so floating surfaces blur only the in-app Avalonia canvas underneath with
/// zero square-corner artifacts, zero OS desktop bleed-through, and clean opaque fallback.
/// </summary>
[PseudoClasses(":blur-active", ":blur-disabled")]
[TemplatePart("PART_ClipHost", typeof(Panel))]
[TemplatePart("PART_BackdropLayer", typeof(Border))]
[TemplatePart("PART_TintLayer", typeof(Border))]
public partial class GlassSurface : ContentControl
{
    private static bool s_isStartupGlassDeferred;
    internal static event EventHandler? StartupDeferralChanged;

    private Panel? _clipHost;
    private Border? _backdropLayer;
    private Border? _tintLayer;
    private RectangleGeometry? _clipHostGeometry;
    private RectangleGeometry? _backdropClipGeometry;
    private double _lastClipWidth = double.NaN;
    private double _lastClipHeight = double.NaN;
    private double _lastClipCorner = double.NaN;
    private bool _hasValidBounds;
    private bool? _appliedBlurActive;
    private double _appliedBlurRadius = double.NaN;
    private bool _isSubscribed;

    static GlassSurface()
    {
        IsBlurEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BlurRadiusProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsGlobalTransparencyEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsVisibleProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BoundsProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.OnBoundsChanged());
        CornerRadiusProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateRoundedClip());
    }

    /// <summary>
    /// Gets whether live backdrop blur rendering is currently deferred during startup Frame 1 uncloak.
    /// </summary>
    public static bool IsStartupGlassDeferred => s_isStartupGlassDeferred;

    /// <summary>
    /// Enables or disables startup glass deferral across all <see cref="GlassSurface"/> instances
    /// so Frame 1 renders cleanly before GPU backdrop blur activates.
    /// </summary>
    public static void SetStartupGlassDeferral(bool deferred)
    {
        if (s_isStartupGlassDeferred == deferred)
        {
            return;
        }

        s_isStartupGlassDeferred = deferred;
        StartupDeferralChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Gets or sets whether live backdrop blur is enabled for this surface.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    /// <summary>
    /// Gets or sets the native <see cref="Visual.BackdropEffect"/> Gaussian blur radius in DIPs.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 35.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Gets or sets whether application-wide glass transparency is currently enabled.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlobalTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets whether live backdrop blur is effectively active on this surface right now.
    /// Automatically evaluates to <see langword="false"/> when hidden, collapsed, startup-deferred,
    /// or global glass transparency is turned off.
    /// </summary>
    public bool IsEffectiveBlurActive =>
        !s_isStartupGlassDeferred &&
        IsBlurEnabled &&
        IsGlobalTransparencyEnabled &&
        IsVisible &&
        double.IsFinite(Bounds.Width) &&
        double.IsFinite(Bounds.Height) &&
        Bounds.Width > 0 &&
        Bounds.Height > 0;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _clipHost = e.NameScope.Find<Panel>("PART_ClipHost");
        _backdropLayer = e.NameScope.Find<Border>("PART_BackdropLayer");
        _tintLayer = e.NameScope.Find<Border>("PART_TintLayer");
        _clipHostGeometry = null;
        _backdropClipGeometry = null;
        _lastClipWidth = double.NaN;
        _lastClipHeight = double.NaN;
        _lastClipCorner = double.NaN;
        _appliedBlurActive = null;
        _appliedBlurRadius = double.NaN;
        UpdateRoundedClip();
        UpdateGlassState();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            StartupDeferralChanged += OnStartupDeferralChanged;
        }

        UpdateRoundedClip();
        UpdateGlassState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            StartupDeferralChanged -= OnStartupDeferralChanged;
        }

        _appliedBlurActive = null;
        _appliedBlurRadius = double.NaN;

        if (_backdropLayer is not null)
        {
            _backdropLayer.BackdropEffect = null;
            _backdropLayer.IsVisible = false;
        }
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateGlassState();

    private void OnBoundsChanged()
    {
        UpdateRoundedClip();

        bool hasValidBounds =
            double.IsFinite(Bounds.Width) &&
            double.IsFinite(Bounds.Height) &&
            Bounds.Width > 0 &&
            Bounds.Height > 0;

        if (hasValidBounds != _hasValidBounds)
        {
            _hasValidBounds = hasValidBounds;
            UpdateGlassState();
        }
    }

    private void UpdateRoundedClip()
    {
        if (_clipHost is null && _backdropLayer is null)
        {
            return;
        }

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        double maxRadius = Math.Min(width, height) / 2.0;
        double corner = Math.Clamp(CornerRadius.TopLeft, 0.0, maxRadius);

        if (Math.Abs(width - _lastClipWidth) < 0.01 &&
            Math.Abs(height - _lastClipHeight) < 0.01 &&
            Math.Abs(corner - _lastClipCorner) < 0.01)
        {
            return;
        }

        _lastClipWidth = width;
        _lastClipHeight = height;
        _lastClipCorner = corner;

        var rect = new Rect(0, 0, width, height);

        if (_clipHost is not null)
        {
            if (_clipHostGeometry is null)
            {
                _clipHostGeometry = new RectangleGeometry(rect, corner, corner);
                _clipHost.Clip = _clipHostGeometry;
            }
            else
            {
                _clipHostGeometry.Rect = rect;
                _clipHostGeometry.RadiusX = corner;
                _clipHostGeometry.RadiusY = corner;
            }
        }

        if (_backdropLayer is not null)
        {
            if (_backdropClipGeometry is null)
            {
                _backdropClipGeometry = new RectangleGeometry(rect, corner, corner);
                _backdropLayer.Clip = _backdropClipGeometry;
            }
            else
            {
                _backdropClipGeometry.Rect = rect;
                _backdropClipGeometry.RadiusX = corner;
                _backdropClipGeometry.RadiusY = corner;
            }
        }
    }

    private void UpdateGlassState()
    {
        bool active = IsEffectiveBlurActive;
        double effectiveRadius = active && double.IsFinite(BlurRadius) && BlurRadius > 0.01 ? BlurRadius : 0.0;

        if (_appliedBlurActive == active &&
            (!active || Math.Abs(_appliedBlurRadius - effectiveRadius) < 0.01))
        {
            return;
        }

        _appliedBlurActive = active;
        _appliedBlurRadius = effectiveRadius;

        PseudoClasses.Set(":blur-active", active);
        PseudoClasses.Set(":blur-disabled", !active);

        if (_tintLayer is not null)
        {
            _tintLayer.IsVisible = active;
        }

        if (_backdropLayer is null)
        {
            return;
        }

        if (!active)
        {
            _backdropLayer.BackdropEffect = null;
            _backdropLayer.IsVisible = false;
            return;
        }

        _backdropLayer.BackdropEffect = effectiveRadius > 0.01
            ? new BlurEffect { Radius = effectiveRadius }
            : null;
        _backdropLayer.IsVisible = true;
    }
}
