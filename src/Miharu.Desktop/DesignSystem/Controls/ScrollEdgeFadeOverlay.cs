using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Identifies whether a <see cref="ScrollEdgeFadeOverlay"/> sits along the top or bottom scroll edge.
/// </summary>
public enum ScrollEdgePlacement
{
    Top,
    Bottom
}

/// <summary>
/// Non-interactive progressive blur and soft alpha-fade overlay placed over the top and bottom
/// edges of scrollable surfaces so cards dissolve smoothly instead of hard-clipping.
/// Automatically disables live <see cref="Visual.BackdropEffect"/> when hidden or glass is off.
/// </summary>
public partial class ScrollEdgeFadeOverlay : Panel
{
    private readonly Border[] _blurStrips = new Border[3];
    private readonly Border _fadeOverlay;
    private bool _isSubscribed;

    static ScrollEdgeFadeOverlay()
    {
        EdgeProperty.Changed.AddClassHandler<ScrollEdgeFadeOverlay>((c, _) => c.UpdateVisuals());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<ScrollEdgeFadeOverlay>((c, _) => c.UpdateVisuals());
        IsVisibleProperty.Changed.AddClassHandler<ScrollEdgeFadeOverlay>((c, _) => c.UpdateVisuals());
        BoundsProperty.Changed.AddClassHandler<ScrollEdgeFadeOverlay>((c, _) => c.UpdateVisuals());
    }

    public ScrollEdgeFadeOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        var stripGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,*,*"),
            IsHitTestVisible = false
        };

        for (int i = 0; i < _blurStrips.Length; i++)
        {
            var strip = new Border
            {
                Background = Brushes.Transparent,
                IsHitTestVisible = false,
                BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout
            };
            Grid.SetRow(strip, i);
            _blurStrips[i] = strip;
            stripGrid.Children.Add(strip);
        }

        _fadeOverlay = new Border
        {
            IsHitTestVisible = false
        };

        Children.Add(stripGrid);
        Children.Add(_fadeOverlay);
        UpdateVisuals();
    }

    /// <summary>
    /// Controls whether the progressive blur and gradient fade run from top-to-bottom or bottom-to-top.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = ScrollEdgePlacement.Top)]
    public partial ScrollEdgePlacement Edge { get; set; }

    /// <summary>
    /// Controls whether live backdrop blur strips are enabled (tracks global glass transparency).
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

        UpdateVisuals();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            GlassSurface.StartupDeferralChanged -= OnStartupDeferralChanged;
        }

        DisableBlurStrips();
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateVisuals();

    private void UpdateVisuals()
    {
        string resourceKey = Edge == ScrollEdgePlacement.Top
            ? "Brush.ScrollFade.Top"
            : "Brush.ScrollFade.Bottom";

        _fadeOverlay[!Border.BackgroundProperty] = this.GetResourceObservable(resourceKey).ToBinding();

        bool blurActive = IsGlassTransparencyEnabled &&
                          !GlassSurface.IsStartupGlassDeferred &&
                          IsVisible &&
                          Bounds.Width > 0 &&
                          Bounds.Height > 0;

        if (!blurActive)
        {
            DisableBlurStrips();
            return;
        }

        ReadOnlySpan<double> radii = Edge == ScrollEdgePlacement.Top
            ? [12.0, 6.0, 2.0]
            : [2.0, 6.0, 12.0];

        for (int i = 0; i < _blurStrips.Length; i++)
        {
            _blurStrips[i].BackdropEffect = new BlurEffect { Radius = radii[i] };
            _blurStrips[i].IsVisible = true;
        }
    }

    private void DisableBlurStrips()
    {
        for (int i = 0; i < _blurStrips.Length; i++)
        {
            _blurStrips[i].BackdropEffect = null;
            _blurStrips[i].IsVisible = false;
        }
    }
}
