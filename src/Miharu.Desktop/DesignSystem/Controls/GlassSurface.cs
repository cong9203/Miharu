using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using LiquidGlassAvaloniaUI;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Internal Floating Glass surface container backed by <see cref="LiquidGlassSurface"/> with
/// exact G² continuous rounded corners, automatic live-blur gating whenever hidden, collapsed,
/// startup-deferred, or glass transparency is disabled, and clean opaque fallback.
/// </summary>
[PseudoClasses(":blur-active", ":blur-disabled")]
[TemplatePart("PART_LiquidGlass", typeof(LiquidGlassSurface))]
public partial class GlassSurface : ContentControl
{
    private static bool s_isStartupGlassDeferred;
    private static event EventHandler? StartupDeferralChanged;

    private LiquidGlassSurface? _liquidGlass;
    private bool _isSubscribed;

    static GlassSurface()
    {
        IsBlurEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BlurRadiusProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsGlobalTransparencyEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        IsVisibleProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
        BoundsProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateGlassState());
    }

    /// <summary>
    /// Gets whether live liquid glass rendering is currently deferred during startup Frame 1 uncloak.
    /// </summary>
    public static bool IsStartupGlassDeferred => s_isStartupGlassDeferred;

    /// <summary>
    /// Enables or disables startup glass deferral across all <see cref="GlassSurface"/> instances
    /// so Frame 1 renders cleanly before GPU backdrop shaders activate.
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
    /// Gets or sets whether live blur is enabled for this surface.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    /// <summary>
    /// Gets or sets the fallback backdrop blur radius in device-independent pixels.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 16.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Gets or sets whether application-wide glass transparency is currently enabled.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlobalTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets whether live liquid glass rendering is effectively active on this surface right now.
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
        _liquidGlass = e.NameScope.Find<LiquidGlassSurface>("PART_LiquidGlass");
        ApplyTuningParameters();
        UpdateGlassState();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe();
        ApplyTuningParameters();
        UpdateGlassState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unsubscribe();

        if (_liquidGlass is not null)
        {
            _liquidGlass.IsVisible = false;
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
        // TODO: Temporary glass tuner — remove subscription once values are finalized.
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
        // TODO: Temporary glass tuner — remove subscription once values are finalized.
        GlassTuningOptions.Shared.PropertyChanged -= OnTuningPropertyChanged;
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateGlassState();

    private void OnTuningPropertyChanged(object? sender, PropertyChangedEventArgs e) => ApplyTuningParameters();

    private void ApplyTuningParameters()
    {
        if (_liquidGlass is null)
        {
            return;
        }

        GlassTuningOptions.Shared.ApplyTo(_liquidGlass);
    }

    private void UpdateGlassState()
    {
        bool active = IsEffectiveBlurActive;
        PseudoClasses.Set(":blur-active", active);
        PseudoClasses.Set(":blur-disabled", !active);

        if (_liquidGlass is null)
        {
            return;
        }

        _liquidGlass.IsVisible = active;
    }
}
