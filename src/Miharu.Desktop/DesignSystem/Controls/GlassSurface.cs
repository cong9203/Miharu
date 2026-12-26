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
    private bool _isSubscribed;

    static GlassSurface()
    {
        IsBlurEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BlurRadiusProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsGlobalTransparencyEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsVisibleProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BoundsProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.OnGeometryOrVisibilityChanged());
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

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateRoundedClip();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _clipHost = e.NameScope.Find<Panel>("PART_ClipHost");
        _backdropLayer = e.NameScope.Find<Border>("PART_BackdropLayer");
        _tintLayer = e.NameScope.Find<Border>("PART_TintLayer");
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

        if (_backdropLayer is not null)
        {
            _backdropLayer.BackdropEffect = null;
            _backdropLayer.IsVisible = false;
        }
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateGlassState();

    private void OnGeometryOrVisibilityChanged()
    {
        UpdateRoundedClip();
        UpdateGlassState();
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
        var rect = new Rect(0, 0, width, height);

        if (_clipHost is not null)
        {
            _clipHost.Clip = new RectangleGeometry(rect, corner, corner);
        }

        if (_backdropLayer is not null)
        {
            _backdropLayer.Clip = new RectangleGeometry(rect, corner, corner);
        }
    }

    private void UpdateGlassState()
    {
        bool active = IsEffectiveBlurActive;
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

        _backdropLayer.BackdropEffect = double.IsFinite(BlurRadius) && BlurRadius > 0.01
            ? new BlurEffect { Radius = BlurRadius }
            : null;
        _backdropLayer.IsVisible = true;
        _backdropLayer.InvalidateVisual();
    }
}
