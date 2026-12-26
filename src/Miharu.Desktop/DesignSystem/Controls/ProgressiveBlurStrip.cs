using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Identifies whether a <see cref="ProgressiveBlurStrip"/> tapers from the top or bottom scroll edge.
/// </summary>
public enum ProgressiveBlurEdge
{
    Top,
    Bottom
}

/// <summary>
/// Non-interactive, 100% transparent stepped <see cref="Visual.BackdropEffect"/> blur strip
/// (zero opaque canvas fill) layered over scroll clip zones so cards blur progressively as they
/// slide behind the floating header or out the bottom edge. Live blur is strictly disabled
/// whenever hidden, startup-deferred, or global glass transparency is off.
/// </summary>
public partial class ProgressiveBlurStrip : Panel
{
    private readonly Border[] _strips = new Border[3];
    private bool _isSubscribed;

    static ProgressiveBlurStrip()
    {
        EdgeProperty.Changed.AddClassHandler<ProgressiveBlurStrip>((c, _) => c.UpdateBlurStrips());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<ProgressiveBlurStrip>((c, _) => c.UpdateBlurStrips());
        IsVisibleProperty.Changed.AddClassHandler<ProgressiveBlurStrip>((c, _) => c.UpdateBlurStrips());
        BoundsProperty.Changed.AddClassHandler<ProgressiveBlurStrip>((c, _) => c.UpdateBlurStrips());
    }

    public ProgressiveBlurStrip()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,*,*"),
            IsHitTestVisible = false
        };

        for (int i = 0; i < _strips.Length; i++)
        {
            var strip = new Border
            {
                Background = Brushes.Transparent,
                IsHitTestVisible = false,
                BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout
            };
            Grid.SetRow(strip, i);
            _strips[i] = strip;
            grid.Children.Add(strip);
        }

        Children.Add(grid);
        UpdateBlurStrips();
    }

    /// <summary>
    /// Controls whether blur strength tapers from top-to-bottom (<see cref="ProgressiveBlurEdge.Top"/>)
    /// or bottom-to-top (<see cref="ProgressiveBlurEdge.Bottom"/>).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = ProgressiveBlurEdge.Top)]
    public partial ProgressiveBlurEdge Edge { get; set; }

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

        UpdateBlurStrips();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_isSubscribed)
        {
            _isSubscribed = false;
            GlassSurface.StartupDeferralChanged -= OnStartupDeferralChanged;
        }

        DisableStrips();
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateBlurStrips();

    private void UpdateBlurStrips()
    {
        bool active = IsGlassTransparencyEnabled &&
                      !GlassSurface.IsStartupGlassDeferred &&
                      IsVisible &&
                      Bounds.Width > 0 &&
                      Bounds.Height > 0;

        if (!active)
        {
            DisableStrips();
            return;
        }

        ReadOnlySpan<double> radii = Edge == ProgressiveBlurEdge.Top
            ? [14.0, 6.0, 2.0]
            : [2.0, 6.0, 14.0];

        for (int i = 0; i < _strips.Length; i++)
        {
            _strips[i].BackdropEffect = new BlurEffect { Radius = radii[i] };
            _strips[i].IsVisible = true;
        }
    }

    private void DisableStrips()
    {
        for (int i = 0; i < _strips.Length; i++)
        {
            _strips[i].BackdropEffect = null;
            _strips[i].IsVisible = false;
        }
    }
}
