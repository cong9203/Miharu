using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LiquidGlassAvaloniaUI;
using LiquidGlassAvaloniaUI.Rendering;

namespace Miharu.Desktop.DesignSystem.Controls;

// TODO: Temporary glass & ambient tuner — remove once values are finalized.
/// <summary>
/// Shared live-bound parameter bag exposing every configurable property of <see cref="LiquidGlassSurface"/>
/// so all <see cref="GlassSurface"/> instances update in real time during visual tuning.
/// </summary>
public sealed partial class GlassTuningOptions : ObservableObject
{
    private bool _isBatchUpdating;

    public static GlassTuningOptions Shared { get; } = new();

    public GlassTuningOptions()
    {
        ApplyPreset(LiquidGlassPreset.Subtle, markCustomized: false);
    }

    public bool HasUserOverrides { get; private set; }

    // --- Preset & Geometry ---
    [ObservableProperty]
    private LiquidGlassPreset _preset = LiquidGlassPreset.Subtle;

    [ObservableProperty]
    private double _cornerSmoothing = 1.0;

    [ObservableProperty]
    private bool _isInteractive;

    [ObservableProperty]
    private double _interactiveScaleDip = 5.0;

    // --- Blur & Tint ---
    [ObservableProperty]
    private double _blurRadius = 16.0;

    [ObservableProperty]
    private bool _blurEdge = true;

    [ObservableProperty]
    private string _tintHex = "#1AFFFFFF";

    [ObservableProperty]
    private double _tintAlpha = 26.0;

    // --- Refraction & Optics ---
    [ObservableProperty]
    private double _indexOfRefraction = 1.28;

    [ObservableProperty]
    private double _refractionDistance = 0.025;

    [ObservableProperty]
    private double _refractionThickness = 14.0;

    [ObservableProperty]
    private double _dispersion = 3.0;

    // --- Fresnel Rim ---
    [ObservableProperty]
    private double _fresnelIntensity = 0.16;

    [ObservableProperty]
    private double _fresnelRange = 30.0;

    [ObservableProperty]
    private double _fresnelHardness = 0.20;

    // --- Specular Glare ---
    [ObservableProperty]
    private double _glareIntensity = 0.65;

    [ObservableProperty]
    private double _glareOppositeIntensity = 0.80;

    [ObservableProperty]
    private double _glareRange = 30.0;

    [ObservableProperty]
    private double _glareHardness = 0.20;

    [ObservableProperty]
    private double _glareConvergence = 0.50;

    [ObservableProperty]
    private double _glareAngle = -45.0;

    // --- Dark Edge Separation ---
    [ObservableProperty]
    private double _darkEdgeIntensity = 0.40;

    [ObservableProperty]
    private double _darkEdgeWidth = 1.0;

    [ObservableProperty]
    private double _darkEdgeRange = 0.75;

    [ObservableProperty]
    private double _darkEdgeFade = 0.67;

    [ObservableProperty]
    private double _darkEdgeSoftness;

    [ObservableProperty]
    private double _darkEdgeLighting = 0.25;

    // --- Cast Shadow ---
    [ObservableProperty]
    private double _shadowIntensity = 0.12;

    [ObservableProperty]
    private double _shadowExpand = 18.0;

    [ObservableProperty]
    private double _shadowOffsetX;

    [ObservableProperty]
    private double _shadowOffsetY = 6.0;

    [ObservableProperty]
    private string _shadowColorHex = "#FF000000";

    [ObservableProperty]
    private double _shadowAlpha = 255.0;

    public Color Tint => ParseColorOrDefault(TintHex, Colors.Transparent);

    public Color ShadowColor => ParseColorOrDefault(ShadowColorHex, Colors.Black);

    public Vector ShadowOffset => new(ShadowOffsetX, ShadowOffsetY);

    public void ApplyThemeDefaultsIfUnmodified(bool isDarkTheme)
    {
        if (HasUserOverrides)
        {
            return;
        }

        ResetToDefaults(isDarkTheme);
    }

    public void ResetToDefaults(bool isDarkTheme)
    {
        LiquidGlassPreset defaultPreset = isDarkTheme
            ? LiquidGlassPreset.Dark
            : LiquidGlassPreset.Subtle;

        ApplyPreset(defaultPreset, markCustomized: false);
    }

    public void ApplyPreset(LiquidGlassPreset preset, bool markCustomized = true)
    {
        LiquidGlassRenderParams p = LiquidGlassRenderParams.ForPreset(preset);

        _isBatchUpdating = true;
        try
        {
            Preset = preset;
            CornerSmoothing = 1.0;
            IsInteractive = false;
            InteractiveScaleDip = 5.0;

            BlurRadius = p.BlurRadius;
            BlurEdge = p.BlurEdge;
            TintHex = FormatColorHex(p.Tint);
            TintAlpha = p.Tint.A;

            IndexOfRefraction = p.IndexOfRefraction;
            RefractionDistance = p.RefractionDistance;
            RefractionThickness = p.RefractionThickness;
            Dispersion = p.Dispersion;

            FresnelIntensity = p.FresnelIntensity;
            FresnelRange = p.FresnelRange;
            FresnelHardness = p.FresnelHardness;

            GlareIntensity = p.GlareIntensity;
            GlareOppositeIntensity = p.GlareOppositeIntensity;
            GlareRange = p.GlareRange;
            GlareHardness = p.GlareHardness;
            GlareConvergence = p.GlareConvergence;
            GlareAngle = p.GlareAngleDegrees;

            DarkEdgeIntensity = p.DarkEdgeIntensity;
            DarkEdgeWidth = p.DarkEdgeWidth;
            DarkEdgeRange = p.DarkEdgeRange;
            DarkEdgeFade = p.DarkEdgeFade;
            DarkEdgeSoftness = p.DarkEdgeSoftness;
            DarkEdgeLighting = p.DarkEdgeLighting;

            ShadowIntensity = p.ShadowIntensity;
            ShadowExpand = p.ShadowExpand;
            ShadowOffsetX = p.ShadowOffset.X;
            ShadowOffsetY = p.ShadowOffset.Y;
            ShadowColorHex = FormatColorHex(p.ShadowColor);
            ShadowAlpha = p.ShadowColor.A;

            HasUserOverrides = markCustomized;
        }
        finally
        {
            _isBatchUpdating = false;
        }

        OnPropertyChanged(nameof(Tint));
        OnPropertyChanged(nameof(ShadowColor));
        OnPropertyChanged(nameof(ShadowOffset));
    }

    public void ApplyTo(LiquidGlassSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);

        surface.Preset = Preset;
        surface.CornerSmoothing = CornerSmoothing;
        surface.IsInteractive = IsInteractive;
        surface.InteractiveScaleDip = InteractiveScaleDip;

        surface.BlurRadius = BlurRadius;
        surface.BlurEdge = BlurEdge;
        surface.Tint = Tint;

        surface.IndexOfRefraction = IndexOfRefraction;
        surface.RefractionDistance = RefractionDistance;
        surface.RefractionThickness = RefractionThickness;
        surface.Dispersion = Dispersion;

        surface.FresnelIntensity = FresnelIntensity;
        surface.FresnelRange = FresnelRange;
        surface.FresnelHardness = FresnelHardness;

        surface.GlareIntensity = GlareIntensity;
        surface.GlareOppositeIntensity = GlareOppositeIntensity;
        surface.GlareRange = GlareRange;
        surface.GlareHardness = GlareHardness;
        surface.GlareConvergence = GlareConvergence;
        surface.GlareAngle = GlareAngle;

        surface.DarkEdgeIntensity = DarkEdgeIntensity;
        surface.DarkEdgeWidth = DarkEdgeWidth;
        surface.DarkEdgeRange = DarkEdgeRange;
        surface.DarkEdgeFade = DarkEdgeFade;
        surface.DarkEdgeSoftness = DarkEdgeSoftness;
        surface.DarkEdgeLighting = DarkEdgeLighting;

        surface.ShadowIntensity = ShadowIntensity;
        surface.ShadowExpand = ShadowExpand;
        surface.ShadowOffset = ShadowOffset;
        surface.ShadowColor = ShadowColor;
    }

    public string FormatAsXaml(bool? isAmbientTintEnabled = null, double? ambientTintOpacity = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<glass:LiquidGlassSurface");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    Preset=\"{Preset}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    CornerSmoothing=\"{CornerSmoothing:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    IsInteractive=\"{IsInteractive}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    InteractiveScaleDip=\"{InteractiveScaleDip:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    BlurRadius=\"{BlurRadius:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    BlurEdge=\"{BlurEdge}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    Tint=\"{FormatColorHex(Tint)}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    IndexOfRefraction=\"{IndexOfRefraction:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    RefractionDistance=\"{RefractionDistance:F3}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    RefractionThickness=\"{RefractionThickness:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    Dispersion=\"{Dispersion:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    FresnelIntensity=\"{FresnelIntensity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    FresnelRange=\"{FresnelRange:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    FresnelHardness=\"{FresnelHardness:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareIntensity=\"{GlareIntensity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareOppositeIntensity=\"{GlareOppositeIntensity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareRange=\"{GlareRange:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareHardness=\"{GlareHardness:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareConvergence=\"{GlareConvergence:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    GlareAngle=\"{GlareAngle:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeIntensity=\"{DarkEdgeIntensity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeWidth=\"{DarkEdgeWidth:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeRange=\"{DarkEdgeRange:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeFade=\"{DarkEdgeFade:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeSoftness=\"{DarkEdgeSoftness:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    DarkEdgeLighting=\"{DarkEdgeLighting:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    ShadowIntensity=\"{ShadowIntensity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    ShadowExpand=\"{ShadowExpand:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    ShadowOffset=\"{ShadowOffsetX:F1},{ShadowOffsetY:F1}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    ShadowColor=\"{FormatColorHex(ShadowColor)}\" />");

        if (isAmbientTintEnabled.HasValue && ambientTintOpacity.HasValue)
        {
            sb.AppendLine();
            sb.AppendLine("<!-- Ambient Tint -->");
            sb.AppendLine(CultureInfo.InvariantCulture, $"<!-- IsAmbientTintEnabled=\"{isAmbientTintEnabled.Value}\" -->");
            sb.AppendLine(CultureInfo.InvariantCulture, $"<x:Double x:Key=\"Opacity.AmbientTint\">{ambientTintOpacity.Value:F2}</x:Double>");
        }

        return sb.ToString().TrimEnd();
    }

    partial void OnPresetChanged(LiquidGlassPreset value)
    {
        if (_isBatchUpdating)
        {
            return;
        }

        ApplyPreset(value, markCustomized: true);
    }

    partial void OnTintHexChanged(string value)
    {
        if (_isBatchUpdating)
        {
            return;
        }

        HasUserOverrides = true;
        if (Color.TryParse(value, out Color parsed))
        {
            _isBatchUpdating = true;
            try
            {
                TintAlpha = parsed.A;
            }
            finally
            {
                _isBatchUpdating = false;
            }
        }

        OnPropertyChanged(nameof(Tint));
    }

    partial void OnTintAlphaChanged(double value)
    {
        if (_isBatchUpdating)
        {
            return;
        }

        HasUserOverrides = true;
        Color current = ParseColorOrDefault(TintHex, Colors.White);
        byte alpha = (byte)Math.Clamp(Math.Round(value), 0, 255);
        Color updated = Color.FromArgb(alpha, current.R, current.G, current.B);

        _isBatchUpdating = true;
        try
        {
            TintHex = FormatColorHex(updated);
        }
        finally
        {
            _isBatchUpdating = false;
        }

        OnPropertyChanged(nameof(Tint));
    }

    partial void OnShadowColorHexChanged(string value)
    {
        if (_isBatchUpdating)
        {
            return;
        }

        HasUserOverrides = true;
        if (Color.TryParse(value, out Color parsed))
        {
            _isBatchUpdating = true;
            try
            {
                ShadowAlpha = parsed.A;
            }
            finally
            {
                _isBatchUpdating = false;
            }
        }

        OnPropertyChanged(nameof(ShadowColor));
    }

    partial void OnShadowAlphaChanged(double value)
    {
        if (_isBatchUpdating)
        {
            return;
        }

        HasUserOverrides = true;
        Color current = ParseColorOrDefault(ShadowColorHex, Colors.Black);
        byte alpha = (byte)Math.Clamp(Math.Round(value), 0, 255);
        Color updated = Color.FromArgb(alpha, current.R, current.G, current.B);

        _isBatchUpdating = true;
        try
        {
            ShadowColorHex = FormatColorHex(updated);
        }
        finally
        {
            _isBatchUpdating = false;
        }

        OnPropertyChanged(nameof(ShadowColor));
    }

    partial void OnShadowOffsetXChanged(double value)
    {
        if (!_isBatchUpdating)
        {
            HasUserOverrides = true;
            OnPropertyChanged(nameof(ShadowOffset));
        }
    }

    partial void OnShadowOffsetYChanged(double value)
    {
        if (!_isBatchUpdating)
        {
            HasUserOverrides = true;
            OnPropertyChanged(nameof(ShadowOffset));
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_isBatchUpdating && e.PropertyName is not (nameof(Tint) or nameof(ShadowColor) or nameof(ShadowOffset)))
        {
            HasUserOverrides = true;
        }

        base.OnPropertyChanged(e);
    }

    private static Color ParseColorOrDefault(string? hex, Color fallback) =>
        !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out Color parsed)
            ? parsed
            : fallback;

    private static string FormatColorHex(Color c) =>
        $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
