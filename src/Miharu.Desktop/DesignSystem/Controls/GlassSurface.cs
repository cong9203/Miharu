using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Internal Floating Glass surface container backed by native Avalonia 12.2
/// <see cref="Visual.BackdropEffect"/> (<see cref="BlurEffect"/>) so floating surfaces blur only
/// the in-app Avalonia canvas underneath with zero OS desktop bleed-through and clean opaque fallback.
/// </summary>
[PseudoClasses(":blur-active", ":blur-disabled")]
[TemplatePart("PART_BackdropLayer", typeof(Border))]
[TemplatePart("PART_TintLayer", typeof(Border))]
[TemplatePart("PART_SpecularBorder", typeof(Border))]
[TemplatePart("PART_HairlineBorder", typeof(Border))]
public partial class GlassSurface : ContentControl
{
    private static bool s_isStartupGlassDeferred;
    private static event EventHandler? StartupDeferralChanged;

    private Border? _backdropLayer;
    private Border? _tintLayer;
    private Border? _specularBorder;
    private Border? _hairlineBorder;
    private bool _isSubscribed;

    static GlassSurface()
    {
        IsBlurEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsGlobalTransparencyEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsVisibleProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BoundsProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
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
        Bounds.Width > 0 &&
        Bounds.Height > 0;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _backdropLayer = e.NameScope.Find<Border>("PART_BackdropLayer");
        _tintLayer = e.NameScope.Find<Border>("PART_TintLayer");
        _specularBorder = e.NameScope.Find<Border>("PART_SpecularBorder");
        _hairlineBorder = e.NameScope.Find<Border>("PART_HairlineBorder");
        UpdateGlassState();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe();
        UpdateGlassState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unsubscribe();

        if (_backdropLayer is not null)
        {
            _backdropLayer.BackdropEffect = null;
            _backdropLayer.IsVisible = false;
        }
    }

    private void Subscribe()
    {
        if (_isSubscribed)
        {
            return;
        }

        _isSubscribed = true;
        StartupDeferralChanged += OnStartupDeferralChanged;
        // TODO: Temporary glass & ambient tuner — remove subscription once values are finalized.
        GlassTuningOptions.Shared.PropertyChanged += OnTuningPropertyChanged;
    }

    private void Unsubscribe()
    {
        if (!_isSubscribed)
        {
            return;
        }

        _isSubscribed = false;
        StartupDeferralChanged -= OnStartupDeferralChanged;
        // TODO: Temporary glass & ambient tuner — remove subscription once values are finalized.
        GlassTuningOptions.Shared.PropertyChanged -= OnTuningPropertyChanged;
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateGlassState();

    private void OnTuningPropertyChanged(object? sender, PropertyChangedEventArgs e) => ApplyTuningParameters();

    private void ApplyTuningParameters()
    {
        GlassTuningOptions options = GlassTuningOptions.Shared;

        if (_specularBorder is not null)
        {
            _specularBorder.Opacity = options.SpecularBorderOpacity;
        }

        if (_hairlineBorder is not null)
        {
            _hairlineBorder.Opacity = options.HairlineBorderOpacity;
        }

        if (_tintLayer is not null)
        {
            _tintLayer.Background = options.CreateTintBrush();
        }

        if (_backdropLayer is null || !IsEffectiveBlurActive)
        {
            return;
        }

        _backdropLayer.BackdropEffectCache = options.CreateBackdropEffectCache();
        if (options.BlurRadius <= 0.01)
        {
            _backdropLayer.BackdropEffect = null;
        }
        else if (_backdropLayer.BackdropEffect is BlurEffect existing)
        {
            existing.Radius = options.BlurRadius;
        }
        else
        {
            _backdropLayer.BackdropEffect = new BlurEffect { Radius = options.BlurRadius };
        }
    }

    private void UpdateGlassState()
    {
        bool active = IsEffectiveBlurActive;
        PseudoClasses.Set(":blur-active", active);
        PseudoClasses.Set(":blur-disabled", !active);

        GlassTuningOptions options = GlassTuningOptions.Shared;

        if (_specularBorder is not null)
        {
            _specularBorder.Opacity = options.SpecularBorderOpacity;
        }

        if (_hairlineBorder is not null)
        {
            _hairlineBorder.Opacity = options.HairlineBorderOpacity;
        }

        if (_tintLayer is not null)
        {
            _tintLayer.Background = options.CreateTintBrush();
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

        _backdropLayer.BackdropEffectCache = options.CreateBackdropEffectCache();
        _backdropLayer.BackdropEffect = options.BlurRadius > 0.01
            ? new BlurEffect { Radius = options.BlurRadius }
            : null;
        _backdropLayer.IsVisible = true;
    }
}
