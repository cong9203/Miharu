using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Miharu.Core.Theming;

namespace Miharu.Desktop.DesignSystem.Theme;

/// <summary>
/// Runtime coordinator for Light/Dark theme switching, Adaptive Dynamic Color (global accent + series dominant override),
/// and global Internal Floating Glass transparency state.
/// </summary>
public sealed class ThemeService
{
    private const double LightAmbientTintOpacity = 0.15;
    private const double DarkAmbientTintOpacity = 0.30;

    private Application? _application;
    private ThemePreference _preference = ThemePreference.System;
    private string _globalAccentHex = AdaptiveColorCalculator.DefaultAccentHex;
    private string? _dynamicOverrideHex;
    private bool _isGlassTransparencyEnabled = true;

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
    /// Raised whenever the effective theme polarity, adaptive palette, or glass transparency setting changes.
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
    /// Gets whether Internal Floating Glass live blur and translucency are globally enabled.
    /// </summary>
    public bool IsGlassTransparencyEnabled => _isGlassTransparencyEnabled;

    /// <summary>
    /// Gets the active ambient canvas tint opacity for the current theme (<c>0.15</c> Light, <c>0.30</c> Dark).
    /// </summary>
    public double AmbientTintOpacity => IsDarkTheme ? DarkAmbientTintOpacity : LightAmbientTintOpacity;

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
        string effectiveSource = _dynamicOverrideHex ?? _globalAccentHex;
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

        // Normalize gradient stops so Opacity.AmbientTint directly controls peak intensity (0.15 Light / 0.30 Dark).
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
        resources["Opacity.AmbientTint"] = isDark ? DarkAmbientTintOpacity : LightAmbientTintOpacity;
    }

    private static Color ToAvaloniaColor(RgbColor rgb, byte alpha = 255) =>
        Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
}
