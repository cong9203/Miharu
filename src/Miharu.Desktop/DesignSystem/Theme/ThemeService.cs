using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Miharu.Core.Theming;

namespace Miharu.Desktop.DesignSystem.Theme;

/// <summary>
/// Runtime coordinator for Light/Dark theme switching, Adaptive Dynamic Color (global accent + series dominant override),
/// ambient canvas tint, and global Internal Floating Glass transparency state.
/// </summary>
public sealed class ThemeService
{
    private const double LightAmbientTintOpacity = 0.20;
    private const double DarkAmbientTintOpacity = 0.40;

    private Application? _application;
    private ThemePreference _preference = ThemePreference.System;
    private string _globalAccentHex = AdaptiveColorCalculator.DefaultAccentHex;
    private string? _dynamicOverrideHex;
    private bool _isAdaptiveCoverTintEnabled = true;
    private bool _isGlassTransparencyEnabled = true;
    private bool _isAmbientTintEnabled = true;

    /// <summary>
    /// Curated 7-color adaptive global accent presets in fixed order (Sky is default).
    /// </summary>
    public static IReadOnlyList<AccentPreset> AccentPresets { get; } =
    [
        new("Sky", "#5B9BD5", "#94C2EE"),
        new("Sage", "#74A882", "#ABD0B3"),
        new("Mint", "#55B0A3", "#9EDDD3"),
        new("Lavender", "#9A86D1", "#C3B6E8"),
        new("Blush", "#D9829A", "#EFB6C6"),
        new("Peach", "#E8936F", "#F6C3AD"),
        new("Butter", "#D4AC4E", "#F0D79C")
    ];

    /// <summary>
    /// Resolves a stored accent hex (Light or Dark variant) to its curated <see cref="AccentPreset"/>, if any.
    /// </summary>
    public static bool TryFindPreset(string? hex, out AccentPreset? preset)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            foreach (AccentPreset candidate in AccentPresets)
            {
                if (string.Equals(candidate.LightHex, hex, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(candidate.DarkHex, hex, StringComparison.OrdinalIgnoreCase))
                {
                    preset = candidate;
                    return true;
                }
            }
        }

        preset = null;
        return false;
    }

    /// <summary>
    /// Normalizes a stored accent hex, migrating the legacy v0.1.2 Indigo default to Sky
    /// and mapping paired Dark preset hexes to their canonical Light hex key.
    /// </summary>
    public static string NormalizeGlobalAccentHex(string? hex)
    {
        if (!AdaptiveColorCalculator.TryParseHex(hex, out RgbColor parsed))
        {
            return AdaptiveColorCalculator.DefaultAccentHex;
        }

        string normalized = parsed.ToHex();
        if (string.Equals(normalized, AdaptiveColorCalculator.LegacyDefaultAccentHex, StringComparison.OrdinalIgnoreCase))
        {
            return AdaptiveColorCalculator.DefaultAccentHex;
        }

        if (TryFindPreset(normalized, out AccentPreset? preset) && preset is not null)
        {
            return preset.LightHex;
        }

        return normalized;
    }

    /// <summary>
    /// Raised whenever the effective theme polarity, adaptive palette, ambient tint, or glass transparency setting changes.
    /// </summary>
    public event EventHandler? ThemeChanged;

    /// <summary>
    /// Gets the currently configured theme preference.
    /// </summary>
    public ThemePreference Preference => _preference;

    /// <summary>
    /// Gets whether the effective resolved theme is currently Dark.
    /// </summary>
    public bool IsDarkTheme
    {
        get
        {
            if (_preference == ThemePreference.Dark)
            {
                return true;
            }

            if (_preference == ThemePreference.Light)
            {
                return false;
            }

            return _application?.ActualThemeVariant == ThemeVariant.Dark;
        }
    }

    /// <summary>
    /// Gets the user's selected global accent hex string.
    /// </summary>
    public string GlobalAccentHex => _globalAccentHex;

    /// <summary>
    /// Gets the active dynamic override hex string (e.g., Series Details cover dominant color), or <see langword="null"/>.
    /// </summary>
    public string? DynamicOverrideHex => _dynamicOverrideHex;

    /// <summary>
    /// Gets whether Series Details cover-extracted dominant color tinting is enabled.
    /// </summary>
    public bool IsAdaptiveCoverTintEnabled => _isAdaptiveCoverTintEnabled;

    /// <summary>
    /// Gets whether Internal Floating Glass live blur and translucency are globally enabled.
    /// </summary>
    public bool IsGlassTransparencyEnabled => _isGlassTransparencyEnabled;

    /// <summary>
    /// Gets whether the ambient canvas wash behind floating glass surfaces is enabled.
    /// </summary>
    public bool IsAmbientTintEnabled => _isAmbientTintEnabled;

    /// <summary>
    /// Gets the active ambient canvas tint opacity for the current theme (<c>0.20</c> Light, <c>0.40</c> Dark, or <c>0.0</c> when disabled).
    /// </summary>
    public double AmbientTintOpacity =>
        _isAmbientTintEnabled
            ? (IsDarkTheme ? DarkAmbientTintOpacity : LightAmbientTintOpacity)
            : 0.0;

    /// <summary>
    /// Gets the most recently computed adaptive accent palette.
    /// </summary>
    public AdaptiveAccentPalette CurrentPalette { get; private set; } =
        AdaptiveColorCalculator.BuildCuratedPalette(AdaptiveColorCalculator.DefaultAccentHex, isDarkTheme: false);

    /// <summary>
    /// Attaches this service to the running Avalonia <see cref="Application"/> and applies initial theme resources.
    /// </summary>
    public void Attach(Application application)
    {
        ArgumentNullException.ThrowIfNull(application);

        if (_application is not null)
        {
            _application.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        }

        _application = application;
        _application.ActualThemeVariantChanged += OnActualThemeVariantChanged;

        ApplyThemeVariant();
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies a full set of appearance preferences in a single pass (used on startup and Reset Settings).
    /// </summary>
    public void ApplyAppearance(
        ThemePreference preference,
        string globalAccentHex,
        bool isAdaptiveCoverTintEnabled,
        bool isGlassTransparencyEnabled,
        bool isAmbientTintEnabled)
    {
        _preference = preference;
        _globalAccentHex = NormalizeGlobalAccentHex(globalAccentHex);

        _isAdaptiveCoverTintEnabled = isAdaptiveCoverTintEnabled;
        _isGlassTransparencyEnabled = isGlassTransparencyEnabled;
        _isAmbientTintEnabled = isAmbientTintEnabled;

        ApplyThemeVariant();
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Switches between System, Light, and Dark theme preferences.
    /// </summary>
    public void SetThemePreference(ThemePreference preference)
    {
        if (_preference == preference)
        {
            return;
        }

        _preference = preference;
        ApplyThemeVariant();
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Toggles directly between Light and Dark themes based on the current effective polarity.
    /// </summary>
    public void ToggleLightDark() =>
        SetThemePreference(IsDarkTheme ? ThemePreference.Light : ThemePreference.Dark);

    /// <summary>
    /// Updates the global accent color used for Library ambient tinting and interactive controls.
    /// </summary>
    public void SetGlobalAccent(string hexColor)
    {
        if (!AdaptiveColorCalculator.TryParseHex(hexColor, out _))
        {
            return;
        }

        string normalized = NormalizeGlobalAccentHex(hexColor);
        if (string.Equals(_globalAccentHex, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _globalAccentHex = normalized;
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Enables or disables cover-extracted dominant color overrides on Series Details.
    /// </summary>
    public void SetAdaptiveCoverTintEnabled(bool enabled)
    {
        if (_isAdaptiveCoverTintEnabled == enabled)
        {
            return;
        }

        _isAdaptiveCoverTintEnabled = enabled;
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies or clears a contextual dynamic color override (e.g., cover-extracted dominant color in Series Details).
    /// </summary>
    public void SetDynamicOverride(string? hexColor)
    {
        string? normalized = AdaptiveColorCalculator.TryParseHex(hexColor, out RgbColor parsed)
            ? parsed.ToHex()
            : null;

        if (string.Equals(_dynamicOverrideHex, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _dynamicOverrideHex = normalized;
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Enables or disables Internal Floating Glass live blur and translucency globally.
    /// </summary>
    public void SetGlassTransparencyEnabled(bool enabled)
    {
        if (_isGlassTransparencyEnabled == enabled)
        {
            return;
        }

        _isGlassTransparencyEnabled = enabled;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Enables or disables the ambient canvas wash behind floating glass surfaces.
    /// </summary>
    public void SetAmbientTintEnabled(bool enabled)
    {
        if (_isAmbientTintEnabled == enabled)
        {
            return;
        }

        _isAmbientTintEnabled = enabled;
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyAdaptiveResources();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyThemeVariant()
    {
        if (_application is null)
        {
            return;
        }

        _application.RequestedThemeVariant = _preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    private void ApplyAdaptiveResources()
    {
        bool isDark = IsDarkTheme;
        string? coverOverride = _isAdaptiveCoverTintEnabled ? _dynamicOverrideHex : null;

        AdaptiveAccentPalette palette;
        if (coverOverride is not null)
        {
            palette = AdaptiveColorCalculator.BuildPalette(coverOverride, isDark);
        }
        else if (TryFindPreset(_globalAccentHex, out AccentPreset? preset) && preset is not null)
        {
            palette = AdaptiveColorCalculator.BuildCuratedPalette(preset.GetHex(isDark), isDark);
        }
        else
        {
            palette = AdaptiveColorCalculator.BuildPalette(_globalAccentHex, isDark);
        }

        CurrentPalette = palette;

        if (_application is null)
        {
            return;
        }

        var resources = _application.Resources;
        Color accentPrimary = ToAvaloniaColor(palette.AccentPrimary);
        Color accentHover = ToAvaloniaColor(palette.AccentHover);
        Color accentPressed = ToAvaloniaColor(palette.AccentPressed);
        Color accentSubtle = ToAvaloniaColor(palette.AccentSubtle, palette.AccentSubtleAlpha);
        Color textOnAccent = ToAvaloniaColor(palette.TextOnAccent);

        resources["Color.Accent.Primary"] = accentPrimary;
        resources["Brush.Accent.Primary"] = new SolidColorBrush(accentPrimary);
        resources["Brush.Accent.Hover"] = new SolidColorBrush(accentHover);
        resources["Brush.Accent.Pressed"] = new SolidColorBrush(accentPressed);
        resources["Brush.Accent.Subtle"] = new SolidColorBrush(accentSubtle);
        resources["Brush.Surface.Selected"] = new SolidColorBrush(accentSubtle);
        resources["Brush.Text.OnAccent"] = new SolidColorBrush(textOnAccent);
        resources["Shadow.FocusRing"] = new BoxShadows(
            new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 0,
                Blur = 0,
                Spread = 3,
                Color = ToAvaloniaColor(palette.AccentPrimary, isDark ? (byte)68 : (byte)56)
            });

        // Normalize gradient stops so Opacity.AmbientTint directly controls peak intensity (0.20 Light / 0.40 Dark).
        var ambientBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.18, 0.12, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.18, 0.12, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.78, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.78, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(ToAvaloniaColor(palette.AmbientTint, 255), 0.0),
                new GradientStop(ToAvaloniaColor(palette.AmbientTint, 85), 0.55),
                new GradientStop(ToAvaloniaColor(palette.AmbientTint, 0), 1.0)
            ]
        };

        resources["Brush.AmbientTint.Primary"] = ambientBrush;
        resources["Opacity.AmbientTint"] = AmbientTintOpacity;
    }

    private static Color ToAvaloniaColor(RgbColor rgb, byte alpha = 255) =>
        Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
}
