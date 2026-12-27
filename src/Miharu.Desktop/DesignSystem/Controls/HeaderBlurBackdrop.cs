using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Non-interactive smooth progressive blur backdrop positioned behind pinned floating headers
/// inside unified <see cref="GlassSurface"/> cards. Combines overlapping feathered
/// <see cref="Visual.BackdropEffect"/> (<see cref="BlurEffect"/>) layers with smooth
/// <see cref="Visual.OpacityMask"/> gradients and a vertical translucent tint wash so scrolled
/// content transitions seamlessly with zero stepped bands or hard edges.
/// Live blur is strictly disabled whenever hidden, startup-deferred, or global glass
/// transparency is turned off.
/// </summary>
public partial class HeaderBlurBackdrop : Panel
{
    private static readonly (double RadiusFactor, double SolidStop, double FadeStop)[] BlurBands =
    [
        (1.00, 0.34, 0.68),
        (0.60, 0.48, 0.82),
        (0.32, 0.62, 0.94),
        (0.14, 0.74, 1.00)
    ];

    private readonly Border[] _blurLayers;
    private readonly Border _tintLayer;
    private readonly Border _fallbackLayer;

    private bool _isSubscribed;
    private bool? _appliedActive;
    private double _appliedRadius = double.NaN;

    static HeaderBlurBackdrop()
    {
        BlurRadiusProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        IsGlassTransparencyEnabledProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        TintBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBrushes());
        FallbackBrushProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBrushes());
        IsVisibleProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
        BoundsProperty.Changed.AddClassHandler<HeaderBlurBackdrop>((c, _) => c.UpdateBlur());
    }

    public HeaderBlurBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        _blurLayers = new Border[BlurBands.Length];
        for (int i = 0; i < BlurBands.Length; i++)
        {
            (_, double solidStop, double fadeStop) = BlurBands[i];
            var layer = new Border
            {
                IsHitTestVisible = false,
                Background = Brushes.Transparent,
                BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout,
                OpacityMask = CreateVerticalFadeMask(solidStop, fadeStop),
                IsVisible = false
            };

            _blurLayers[i] = layer;
            Children.Add(layer);
        }

        _tintLayer = new Border
        {
            IsHitTestVisible = false,
            IsVisible = false
        };
        Children.Add(_tintLayer);

        _fallbackLayer = new Border
        {
            IsHitTestVisible = false,
            IsVisible = false
        };
        Children.Add(_fallbackLayer);
    }

    /// <summary>
    /// Gets or sets the peak Gaussian blur radius in DIPs at the top edge when live blur is active.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 18.0)]
    public partial double BlurRadius { get; set; }

    /// <summary>
    /// Controls whether live progressive backdrop blur is active (tracks global glass transparency).
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsGlassTransparencyEnabled { get; set; }

    /// <summary>
    /// Gets or sets the smooth vertical translucent tint brush layered over the progressive blur.
    /// </summary>
    [GeneratedStyledProperty]
    public partial IBrush? TintBrush { get; set; }

    /// <summary>
    /// Gets or sets the smooth vertical fallback gradient brush used when glass transparency is disabled.
    /// </summary>
    [GeneratedStyledProperty]
    public partial IBrush? FallbackBrush { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            GlassSurface.StartupDeferralChanged += OnStartupDeferralChanged;
        }

        UpdateBrushes();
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

        foreach (Border layer in _blurLayers)
        {
            layer.BackdropEffect = null;
            layer.IsVisible = false;
        }

        _tintLayer.IsVisible = false;
        _fallbackLayer.IsVisible = false;
    }

    private void OnStartupDeferralChanged(object? sender, EventArgs e) => UpdateBlur();

    private void UpdateBrushes()
    {
        _tintLayer.Background = TintBrush;
        _fallbackLayer.Background = FallbackBrush ?? TintBrush;
    }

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
            foreach (Border layer in _blurLayers)
            {
                layer.BackdropEffect = null;
                layer.IsVisible = false;
            }

            _tintLayer.IsVisible = false;
            _fallbackLayer.IsVisible = IsVisible;
            return;
        }

        for (int i = 0; i < _blurLayers.Length; i++)
        {
            double bandRadius = Math.Max(1.0, effectiveRadius * BlurBands[i].RadiusFactor);
            _blurLayers[i].BackdropEffect = new BlurEffect { Radius = bandRadius };
            _blurLayers[i].IsVisible = true;
        }

        _tintLayer.IsVisible = true;
        _fallbackLayer.IsVisible = false;
    }

    private static LinearGradientBrush CreateVerticalFadeMask(double solidStop, double fadeStop) =>
        new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Colors.Black, 0.0),
                new GradientStop(Colors.Black, solidStop),
                new GradientStop(Color.FromArgb(0x70, 0, 0, 0), (solidStop + fadeStop) * 0.5),
                new GradientStop(Colors.Transparent, fadeStop),
                new GradientStop(Colors.Transparent, 1.0)
            ]
        };
}
