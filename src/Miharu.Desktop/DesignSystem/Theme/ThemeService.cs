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
    /// Curated set of global accent presets.
    /// </summary>
    public static IReadOnlyList<AccentPreset> AccentPresets { get; } =
    [
        new("Indigo", "#6366F1"),
        new("Rose", "#E11D48"),
        new("Teal", "#0D9488"),
        new("Amber", "#D97706"),
        new("Sky", "#0284C7"),
        new("Violet", "#7C3AED")
    ];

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
        AdaptiveColorCalculator.BuildPalette(AdaptiveColorCalculator.DefaultAccentHex, isDarkTheme: false);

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
        if (AdaptiveColorCalculator.TryParseHex(globalAccentHex, out RgbColor parsed))
        {
            _globalAccentHex = parsed.ToHex();
        }
        else
        {
            _globalAccentHex = AdaptiveColorCalculator.DefaultAccentHex;
        }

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
        if (!AdaptiveColorCalculator.TryParseHex(hexColor, out RgbColor parsed))
        {
            return;
        }

        string normalized = parsed.ToHex();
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
        string effectiveSource = (_isAdaptiveCoverTintEnabled ? _dynamicOverrideHex : null) ?? _globalAccentHex;
        bool isDark = IsDarkTheme;
        AdaptiveAccentPalette palette = AdaptiveColorCalculator.BuildPalette(effectiveSource, isDark);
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
