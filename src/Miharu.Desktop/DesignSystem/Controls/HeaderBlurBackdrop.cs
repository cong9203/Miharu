using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Non-interactive lightweight frosted translucent header backdrop positioned behind pinned
/// floating headers inside unified <see cref="GlassSurface"/> cards.
/// Remains completely transparent when scrolled at the top (<see cref="IsScrolled"/> is
/// <see langword="false"/>), and fades in smoothly with zero per-frame live GPU blur overhead
/// when content scrolls underneath so large manga/Pixiv grids stay locked at 120Hz.
/// </summary>
public partial class HeaderBlurBackdrop : Border
{
    private bool? _appliedScrolled;
    private bool? _appliedGlassEnabled;

    static HeaderBlurBackdrop()
    {
        IsScrolledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
        TintBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop(forceBrushRefresh: true));
        FallbackBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop(forceBrushRefresh: true));
        IsVisibleProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBackdrop());
    }

    public HeaderBlurBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        BackdropEffect = null;
        Background = Brushes.Transparent;
        Opacity = 0.0;
        Transitions =
        [
            new DoubleTransition
            {
                Property = OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(140),
                Easing = new CubicEaseOut()
            }
        ];
    }

    /// <summary>
    /// Retained for XAML compatibility; live per-frame blur is disabled to keep 120Hz scrolling fast.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 20.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Gets or sets whether the underlying <see cref="ScrollViewer"/> has scrolled past the top edge.
    /// When <see langword="false"/>, the header backdrop is completely transparent.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsScrolled { get; set; }

    /// <summary>
    /// Controls whether translucent frosted tint is active (tracks global glass transparency).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlassTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets or sets the light translucent tint brush layered behind the pinned header.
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
        UpdateBackdrop(forceBrushRefresh: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _appliedScrolled = null;
        _appliedGlassEnabled = null;
        BackdropEffect = null;
        Background = Brushes.Transparent;
        Opacity = 0.0;
    }

    private void UpdateBackdrop(bool forceBrushRefresh = false)
    {
        bool scrolled = IsScrolled && IsVisible;
        bool glassEnabled = IsGlassTransparencyEnabled;

        if (!forceBrushRefresh &&
            _appliedScrolled == scrolled &&
            _appliedGlassEnabled == glassEnabled)
        {
            return;
        }

        _appliedScrolled = scrolled;
        _appliedGlassEnabled = glassEnabled;

        if (!scrolled)
        {
            Opacity = 0.0;
            Background = Brushes.Transparent;
            return;
        }

        Opacity = 1.0;
        Background = glassEnabled
            ? (TintBrush ?? FallbackBrush ?? Brushes.Transparent)
            : (FallbackBrush ?? TintBrush ?? Brushes.Transparent);
    }
}
