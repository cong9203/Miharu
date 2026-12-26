using System.Globalization;
using System.Text;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Miharu.Desktop.DesignSystem.Controls;

// TODO: Temporary glass & ambient tuner — remove once values are finalized.
/// <summary>
/// Shared live-bound parameter bag exposing every configurable native Avalonia 12.2.2
/// <see cref="ExperimentalAcrylicMaterial"/> property and surface rim opacity so all
/// <see cref="GlassSurface"/> instances update in real time during visual tuning.
/// </summary>
public sealed partial class GlassTuningOptions : ObservableObject
{
    private bool _isBatchUpdating;

    public static GlassTuningOptions Shared { get; } = new();

    public GlassTuningOptions()
    {
        ResetToDefaults(isDarkTheme: false);
    }

    public bool HasUserOverrides { get; private set; }

    // --- Native ExperimentalAcrylicMaterial Properties ---
    [ObservableProperty]
    private AcrylicBackgroundSource _backgroundSource = AcrylicBackgroundSource.Digger;

    [ObservableProperty]
    private string _tintColorHex = "#FAFBFD";

    [ObservableProperty]
    private double _tintOpacity = 0.85;

    [ObservableProperty]
    private double _materialOpacity = 0.65;

    [ObservableProperty]
    private double _platformTransparencyCompensationLevel;

    [ObservableProperty]
    private string _fallbackColorHex = "#F4F6FA";

    // --- Surface Specular & Hairline Rim Opacity ---
    [ObservableProperty]
    private double _specularBorderOpacity = 1.0;

    [ObservableProperty]
    private double _hairlineBorderOpacity = 1.0;

    public Color TintColor => ParseColorOrDefault(TintColorHex, Colors.White);

    public Color FallbackColor => ParseColorOrDefault(FallbackColorHex, Colors.White);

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
        _isBatchUpdating = true;
        try
        {
            BackgroundSource = AcrylicBackgroundSource.Digger;

            if (isDarkTheme)
            {
                TintColorHex = "#1A1E27";
                TintOpacity = 0.82;
                MaterialOpacity = 0.62;
                FallbackColorHex = "#1A1E27";
            }
            else
            {
                TintColorHex = "#FAFBFD";
                TintOpacity = 0.85;
                MaterialOpacity = 0.65;
                FallbackColorHex = "#F4F6FA";
            }

            PlatformTransparencyCompensationLevel = 0.0;
            SpecularBorderOpacity = 1.0;
            HairlineBorderOpacity = 1.0;
            HasUserOverrides = false;
        }
        finally
        {
            _isBatchUpdating = false;
        }

        OnPropertyChanged(nameof(TintColor));
        OnPropertyChanged(nameof(FallbackColor));
    }

    public ExperimentalAcrylicMaterial CreateMaterial() =>
        new()
        {
            BackgroundSource = BackgroundSource,
            TintColor = TintColor,
            TintOpacity = TintOpacity,
            MaterialOpacity = MaterialOpacity,
            PlatformTransparencyCompensationLevel = PlatformTransparencyCompensationLevel,
            FallbackColor = FallbackColor
        };

    public void ApplyTo(ExperimentalAcrylicMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);

        material.BackgroundSource = BackgroundSource;
        material.TintColor = TintColor;
        material.TintOpacity = TintOpacity;
        material.MaterialOpacity = MaterialOpacity;
        material.PlatformTransparencyCompensationLevel = PlatformTransparencyCompensationLevel;
        material.FallbackColor = FallbackColor;
    }

    public string FormatAsXaml(bool? isAmbientTintEnabled = null, double? ambientTintOpacity = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<ExperimentalAcrylicMaterial");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    BackgroundSource=\"{BackgroundSource}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    TintColor=\"{FormatRgbHex(TintColor)}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    TintOpacity=\"{TintOpacity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    MaterialOpacity=\"{MaterialOpacity:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    PlatformTransparencyCompensationLevel=\"{PlatformTransparencyCompensationLevel:F2}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    FallbackColor=\"{FormatRgbHex(FallbackColor)}\" />");
        sb.AppendLine(CultureInfo.InvariantCulture, $"<!-- SpecularBorderOpacity=\"{SpecularBorderOpacity:F2}\" HairlineBorderOpacity=\"{HairlineBorderOpacity:F2}\" -->");

        if (isAmbientTintEnabled.HasValue && ambientTintOpacity.HasValue)
        {
            sb.AppendLine();
            sb.AppendLine("<!-- Ambient Tint -->");
            sb.AppendLine(CultureInfo.InvariantCulture, $"<!-- IsAmbientTintEnabled=\"{isAmbientTintEnabled.Value}\" -->");
            sb.AppendLine(CultureInfo.InvariantCulture, $"<x:Double x:Key=\"Opacity.AmbientTint\">{ambientTintOpacity.Value:F2}</x:Double>");
        }

        return sb.ToString().TrimEnd();
    }

    partial void OnTintColorHexChanged(string value)
    {
        if (!_isBatchUpdating)
        {
            HasUserOverrides = true;
            OnPropertyChanged(nameof(TintColor));
        }
    }

    partial void OnFallbackColorHexChanged(string value)
    {
        if (!_isBatchUpdating)
        {
            HasUserOverrides = true;
            OnPropertyChanged(nameof(FallbackColor));
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_isBatchUpdating && e.PropertyName is not (nameof(TintColor) or nameof(FallbackColor)))
        {
            HasUserOverrides = true;
        }

        base.OnPropertyChanged(e);
    }

    private static Color ParseColorOrDefault(string? hex, Color fallback) =>
        !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out Color parsed)
            ? parsed
            : fallback;

    private static string FormatRgbHex(Color c) =>
        c.A == 255
            ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
            : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
