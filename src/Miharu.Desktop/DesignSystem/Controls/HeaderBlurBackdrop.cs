using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Non-interactive slim progressive blur backdrop positioned behind pinned floating headers
/// inside unified <see cref="GlassSurface"/> cards. Wraps each <see cref="Visual.BackdropEffect"/>
/// (<see cref="BlurEffect"/>) layer inside a parent <see cref="Panel"/> carrying a smoothstep
/// vertical <see cref="Visual.OpacityMask"/> gradient so Avalonia's Skia compositor masks the
/// blurred output cleanly to 0% alpha before the bottom edge with zero hard cutoff and zero
/// visible stepped bands.
/// Live blur is automatically disabled whenever hidden, startup-deferred, transition-paused,
/// or global glass transparency is turned off.
/// </summary>
public partial class HeaderBlurBackdrop : Panel
{
    private readonly record struct BlurBandSpec(
        double RadiusFactor,
        double Stop2,
        byte Alpha2,
        double Stop3,
        byte Alpha3,
        double Stop4,
        byte Alpha4,
        double ZeroStop);

    private static readonly BlurBandSpec[] BlurBands =
    [
        new(1.00, 0.22, 0xD8, 0.42, 0x6B, 0.58, 0x1A, 0.70),
        new(0.50, 0.35, 0xC7, 0.58, 0x57, 0x76, 0x14, 0.86),
        new(0.22, 0.48, 0xA6, 0.72, 0x3D, 0.88, 0x0D, 0.97)
    ];

    private readonly Panel[] _maskHosts;
    private readonly Border[] _blurLayers;
    private readonly Border _tintLayer;
    private readonly Border _fallbackLayer;

    private bool _isSubscribed;
    private bool? _appliedBlurActive;
    private bool? _appliedTintActive;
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

        _maskHosts = new Panel[BlurBands.Length];
        _blurLayers = new Border[BlurBands.Length];

        for (int i = 0; i < BlurBands.Length; i++)
        {
            var blurLayer = new Border
            {
                IsHitTestVisible = false,
                Background = Brushes.Transparent,
                BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout
            };

            // OpacityMask MUST live on a parent container around the BackdropEffect visual
            // so Avalonia's Skia PushOpacityMask wraps the volatile backdrop draw in a SaveLayer
            // and feathers the blurred pixels smoothly to 0% alpha with DstIn.
            var maskHost = new Panel
            {
                IsHitTestVisible = false,
                OpacityMask = CreateSmoothVerticalFadeMask(BlurBands[i]),
                IsVisible = false
            };
            maskHost.Children.Add(blurLayer);

            _maskHosts[i] = maskHost;
            _blurLayers[i] = blurLayer;
            Children.Add(maskHost);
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
    [GeneratedStyledProperty(DefaultValue = 14.0)]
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
            GlassSurface.StartupDeferralChanged += OnGlassDeferralChanged;
            GlassSurface.TransitionBlurPausedChanged += OnGlassDeferralChanged;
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
            GlassSurface.StartupDeferralChanged -= OnGlassDeferralChanged;
            GlassSurface.TransitionBlurPausedChanged -= OnGlassDeferralChanged;
        }

        _appliedBlurActive = null;
        _appliedTintActive = null;
        _appliedRadius = double.NaN;

        for (int i = 0; i < _blurLayers.Length; i++)
        {
            _blurLayers[i].BackdropEffect = null;
            _maskHosts[i].IsVisible = false;
        }

        _tintLayer.IsVisible = false;
        _fallbackLayer.IsVisible = false;
    }

    private void OnGlassDeferralChanged(object? sender, EventArgs e) => UpdateBlur();

    private void UpdateBrushes()
    {
        _tintLayer.Background = TintBrush;
        _fallbackLayer.Background = FallbackBrush ?? TintBrush;
    }

    private void UpdateBlur()
    {
        bool hasValidSurface =
            IsVisible &&
            double.IsFinite(Bounds.Width) &&
            double.IsFinite(Bounds.Height) &&
            Bounds.Width > 0 &&
            Bounds.Height > 0;

        bool tintActive = IsGlassTransparencyEnabled &&
                          !GlassSurface.IsStartupGlassDeferred &&
                          hasValidSurface;

        bool liveBlurActive = tintActive &&
                              !GlassSurface.IsTransitionBlurPaused &&
                              double.IsFinite(BlurRadius) &&
                              BlurRadius > 0.01;

        double effectiveRadius = liveBlurActive ? BlurRadius : 0.0;
        if (_appliedBlurActive == liveBlurActive &&
            _appliedTintActive == tintActive &&
            (!liveBlurActive || Math.Abs(_appliedRadius - effectiveRadius) < 0.01))
        {
            return;
        }

        _appliedBlurActive = liveBlurActive;
        _appliedTintActive = tintActive;
        _appliedRadius = effectiveRadius;

        if (!liveBlurActive)
        {
            for (int i = 0; i < _blurLayers.Length; i++)
            {
                _blurLayers[i].BackdropEffect = null;
                _maskHosts[i].IsVisible = false;
            }
        }
        else
        {
            for (int i = 0; i < _blurLayers.Length; i++)
            {
                double bandRadius = Math.Max(1.0, effectiveRadius * BlurBands[i].RadiusFactor);
                _blurLayers[i].BackdropEffect = new BlurEffect { Radius = bandRadius };
                _maskHosts[i].IsVisible = true;
            }
        }

        _tintLayer.IsVisible = tintActive;
        _fallbackLayer.IsVisible = !tintActive && IsVisible;
    }

    private static LinearGradientBrush CreateSmoothVerticalFadeMask(BlurBandSpec spec) =>
        new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Colors.Black, 0.0),
                new GradientStop(Color.FromArgb(spec.Alpha2, 0, 0, 0), spec.Stop2),
                new GradientStop(Color.FromArgb(spec.Alpha3, 0, 0, 0), spec.Stop3),
                new GradientStop(Color.FromArgb(spec.Alpha4, 0, 0, 0), spec.Stop4),
                new GradientStop(Colors.Transparent, spec.ZeroStop),
                new GradientStop(Colors.Transparent, 1.0)
            ]
        };
}
