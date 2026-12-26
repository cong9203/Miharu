using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Internal Floating Glass surface container backed by native Avalonia 12.2.2
/// <see cref="ExperimentalAcrylicBorder"/> / <see cref="ExperimentalAcrylicMaterial"/> with crisp
/// rounded corners, automatic live-acrylic gating whenever hidden, collapsed, startup-deferred,
/// or glass transparency is disabled, and clean opaque fallback.
/// </summary>
[PseudoClasses(":blur-active", ":blur-disabled")]
[TemplatePart("PART_AcrylicBorder", typeof(ExperimentalAcrylicBorder))]
[TemplatePart("PART_SpecularBorder", typeof(Border))]
[TemplatePart("PART_HairlineBorder", typeof(Border))]
public partial class GlassSurface : ContentControl
{
    private static bool s_isStartupGlassDeferred;
    private static event EventHandler? StartupDeferralChanged;

    private ExperimentalAcrylicBorder? _acrylicBorder;
    private ExperimentalAcrylicMaterial? _material;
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
    /// Gets whether live acrylic glass rendering is currently deferred during startup Frame 1 uncloak.
    /// </summary>
    public static bool IsStartupGlassDeferred => s_isStartupGlassDeferred;

    /// <summary>
    /// Enables or disables startup glass deferral across all <see cref="GlassSurface"/> instances
    /// so Frame 1 renders cleanly before live acrylic backdrop sampling activates.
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
    /// Gets or sets whether live frosted acrylic glass is enabled for this surface.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    /// <summary>
    /// Gets or sets whether application-wide glass transparency is currently enabled.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlobalTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets whether live acrylic rendering is effectively active on this surface right now.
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
        _acrylicBorder = e.NameScope.Find<ExperimentalAcrylicBorder>("PART_AcrylicBorder");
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

        if (_acrylicBorder is not null)
        {
            _acrylicBorder.IsVisible = false;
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
        if (_specularBorder is not null)
        {
            _specularBorder.Opacity = GlassTuningOptions.Shared.SpecularBorderOpacity;
        }

        if (_hairlineBorder is not null)
        {
            _hairlineBorder.Opacity = GlassTuningOptions.Shared.HairlineBorderOpacity;
        }

        if (_acrylicBorder is null || !IsEffectiveBlurActive)
        {
            return;
        }

        _material ??= GlassTuningOptions.Shared.CreateMaterial();
        GlassTuningOptions.Shared.ApplyTo(_material);
        _acrylicBorder.Material = _material;
    }

    private void UpdateGlassState()
    {
        bool active = IsEffectiveBlurActive;
        PseudoClasses.Set(":blur-active", active);
        PseudoClasses.Set(":blur-disabled", !active);

        if (_specularBorder is not null)
        {
            _specularBorder.Opacity = GlassTuningOptions.Shared.SpecularBorderOpacity;
        }

        if (_hairlineBorder is not null)
        {
            _hairlineBorder.Opacity = GlassTuningOptions.Shared.HairlineBorderOpacity;
        }

        if (_acrylicBorder is null)
        {
            return;
        }

        if (!active)
        {
            _acrylicBorder.IsVisible = false;
            return;
        }

        _material ??= GlassTuningOptions.Shared.CreateMaterial();
        GlassTuningOptions.Shared.ApplyTo(_material);
        _acrylicBorder.Material = _material;
        _acrylicBorder.IsVisible = true;
    }
}
