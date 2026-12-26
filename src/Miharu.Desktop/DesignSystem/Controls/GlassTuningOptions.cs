using System.Globalization;
using System.Text;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Selectable <see cref="Avalonia.Visual.BackdropEffectCache"/> mode for native Avalonia 12.2 backdrop blur.
/// </summary>
public enum GlassBackdropCacheMode
{
    Default,
    Retained,
    Volatile
}

// TODO: Temporary glass & ambient tuner — remove once values are finalized.
/// <summary>
/// Shared live-bound parameter bag exposing Avalonia 12.2 <see cref="Avalonia.Visual.BackdropEffect"/>
/// (<see cref="BlurEffect"/>), <see cref="BackdropEffectCache"/>, glass tint, and rim opacities so all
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

    // --- Native Avalonia 12.2 BackdropEffect ---
    [ObservableProperty]
    private double _blurRadius = 20.0;

    [ObservableProperty]
    private GlassBackdropCacheMode _cacheMode = GlassBackdropCacheMode.Default;

    // --- Glass Tint Overlay ---
    [ObservableProperty]
    private string _tintColorHex = "#FAFBFD";

    [ObservableProperty]
    private double _tintOpacity = 0.72;

    // --- Surface Specular & Hairline Rim Opacity ---
    [ObservableProperty]
    private double _specularBorderOpacity = 1.0;

    [ObservableProperty]
    private double _hairlineBorderOpacity = 1.0;

    public Color TintColor => ParseColorOrDefault(TintColorHex, Colors.White);

    public IBrush CreateTintBrush() => new SolidColorBrush(TintColor, Math.Clamp(TintOpacity, 0.0, 1.0));

    public BackdropEffectCache? CreateBackdropEffectCache() =>
        CacheMode switch
        {
            GlassBackdropCacheMode.Retained => new RetainedBackdropEffectCache(),
            GlassBackdropCacheMode.Volatile => new VolatileBackdropEffectCache(),
            _ => null
        };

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
            BlurRadius = 20.0;
            CacheMode = GlassBackdropCacheMode.Default;

            if (isDarkTheme)
            {
                TintColorHex = "#1A1E27";
                TintOpacity = 0.68;
            }
            else
            {
                TintColorHex = "#FAFBFD";
                TintOpacity = 0.72;
            }

            SpecularBorderOpacity = 1.0;
            HairlineBorderOpacity = 1.0;
            HasUserOverrides = false;
        }
        finally
        {
            _isBatchUpdating = false;
        }

        OnPropertyChanged(nameof(TintColor));
    }

    public string FormatAsXaml(bool? isAmbientTintEnabled = null, double? ambientTintOpacity = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!-- Native Avalonia 12.2 BackdropEffect -->");
        sb.AppendLine("<Border BackdropEffectBoundsSource=\"Layout\"");
        if (CacheMode != GlassBackdropCacheMode.Default)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"        BackdropEffectCache=\"{CacheMode}\"");
        }

        sb.AppendLine(">");
        sb.AppendLine("  <Border.BackdropEffect>");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    <BlurEffect Radius=\"{BlurRadius:F1}\" />");
        sb.AppendLine("  </Border.BackdropEffect>");
        sb.AppendLine("</Border>");
        sb.AppendLine(CultureInfo.InvariantCulture, $"<!-- TintColor=\"{FormatRgbHex(TintColor)}\" TintOpacity=\"{TintOpacity:F2}\" -->");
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

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_isBatchUpdating && e.PropertyName != nameof(TintColor))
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
