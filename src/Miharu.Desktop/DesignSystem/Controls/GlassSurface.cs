using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Internal Floating Glass surface container featuring a translucent fill, subtle specular border,
/// soft depth shadow, and automatic live-blur gating whenever hidden, collapsed, or glass transparency is disabled.
/// </summary>
[PseudoClasses(":blur-active", ":blur-disabled")]
[TemplatePart("PART_BackdropLayer", typeof(Border))]
public partial class GlassSurface : ContentControl
{
    private Border? _backdropLayer;

    static GlassSurface()
    {
        IsBlurEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateBlurState());
        BlurRadiusProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateBlurState());
        IsGlobalTransparencyEnabledProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateBlurState());
        IsVisibleProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateBlurState());
        BoundsProperty.Changed.AddClassHandler<GlassSurface>((control, _) => control.UpdateBlurState());
    }

    /// <summary>
    /// Gets or sets whether live blur is enabled for this surface.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    /// <summary>
    /// Gets or sets the backdrop blur radius in device-independent pixels.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 18.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Gets or sets whether application-wide glass transparency is currently enabled.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlobalTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets whether live blur is effectively active on this surface right now.
    /// Automatically evaluates to <see langword="false"/> when hidden, collapsed, or transparency is off.
    /// </summary>
    public bool IsEffectiveBlurActive =>
        IsBlurEnabled &&
        IsGlobalTransparencyEnabled &&
        IsVisible &&
        Bounds.Width > 0 &&
        Bounds.Height > 0 &&
        BlurRadius > 0;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _backdropLayer = e.NameScope.Find<Border>("PART_BackdropLayer");
        UpdateBlurState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_backdropLayer is not null)
        {
            _backdropLayer.Effect = null;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateBlurState();
    }

    private void UpdateBlurState()
    {
        bool active = IsEffectiveBlurActive;
        PseudoClasses.Set(":blur-active", active);
        PseudoClasses.Set(":blur-disabled", !active);

        if (_backdropLayer is null)
        {
            return;
        }

        if (!active)
        {
            _backdropLayer.Effect = null;
            return;
        }

        if (_backdropLayer.Effect is BlurEffect existing && Math.Abs(existing.Radius - BlurRadius) < 0.01)
        {
            return;
        }

        _backdropLayer.Effect = new BlurEffect { Radius = BlurRadius };
    }
}
