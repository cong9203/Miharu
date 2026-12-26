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

    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    private static readonly GlassTuningState DefaultLightTuning = new(
        BlurRadius: 35.0,
        TintOpacity: 0.50,
        SpecularBorderOpacity: 1.0,
        HairlineBorderOpacity: 1.0,
        IsAmbientTintEnabled: true,
        AmbientTintOpacity: LightAmbientTintOpacity);

    private static readonly GlassTuningState DefaultDarkTuning = new(
        BlurRadius: 30.0,
        TintOpacity: 0.15,
        SpecularBorderOpacity: 0.0,
        HairlineBorderOpacity: 1.0,
        IsAmbientTintEnabled: true,
        AmbientTintOpacity: DarkAmbientTintOpacity);

    private static readonly Color LightGlassTintBase = Color.Parse("#FAFBFD");
    private static readonly Color DarkGlassTintBase = Color.Parse("#1A1E27");

    private GlassTuningState _lightTuning = DefaultLightTuning;
    private GlassTuningState _darkTuning = DefaultDarkTuning;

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
    public double AmbientTintOpacity => GetActiveGlassTuning().AmbientTintOpacity;

    /// <summary>
    /// Returns the active Light or Dark glass and ambient tuning snapshot.
    /// </summary>
    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    public GlassTuningState GetActiveGlassTuning() => IsDarkTheme ? _darkTuning : _lightTuning;

    /// <summary>
    /// Applies live glass and ambient tint overrides for the currently active Light or Dark theme.
    /// </summary>
    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    public void ApplyGlassTuning(GlassTuningState state)
    {
        if (IsDarkTheme)
        {
            _darkTuning = state;
        }
        else
        {
            _lightTuning = state;
        }

        ApplyGlassTuningResources(IsDarkTheme);
    }

    /// <summary>
    /// Restores the currently active Light or Dark theme's glass and ambient tint parameters to defaults.
    /// </summary>
    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    public void ResetGlassTuningDefaults()
    {
        if (IsDarkTheme)
        {
            _darkTuning = DefaultDarkTuning;
        }
        else
        {
            _lightTuning = DefaultLightTuning;
        }

        ApplyGlassTuningResources(IsDarkTheme);
    }

    /// <summary>
    /// Formats the active theme's tuned glass and ambient values as a paste-ready XAML token snippet.
    /// </summary>
    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    public string BuildGlassTuningSnippet()
    {
        bool isDark = IsDarkTheme;
        GlassTuningState s = isDark ? _darkTuning : _lightTuning;
        Color baseColor = isDark ? DarkGlassTintBase : LightGlassTintBase;
        byte alpha = (byte)Math.Round(Math.Clamp(s.TintOpacity, 0.0, 1.0) * 255.0);
        string fillHex = $"#{alpha:X2}{baseColor.R:X2}{baseColor.G:X2}{baseColor.B:X2}";
        double effectiveAmbient = s.IsAmbientTintEnabled ? s.AmbientTintOpacity : 0.0;

        return $"""
            <!-- {(isDark ? "Dark" : "Light")} Glass & Ambient Tokens -->
            <x:Double x:Key="Blur.Glass.Radius">{s.BlurRadius:0.#}</x:Double>
            <SolidColorBrush x:Key="Brush.Glass.Fill" Color="{fillHex}" />
            <x:Double x:Key="Opacity.Glass.SpecularBorder">{s.SpecularBorderOpacity:0.00}</x:Double>
            <x:Double x:Key="Opacity.Glass.HairlineBorder">{s.HairlineBorderOpacity:0.00}</x:Double>
            <x:Double x:Key="Opacity.AmbientTint">{effectiveAmbient:0.00}</x:Double>
            """;
    }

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
        ApplyGlassTuningResources(isDark);
    }

    // TODO: Temporary glass & ambient tuner — remove once values are finalized.
    private void ApplyGlassTuningResources(bool isDark)
    {
        if (_application is null)
        {
            return;
        }

        var resources = _application.Resources;
        GlassTuningState s = isDark ? _darkTuning : _lightTuning;
        Color baseColor = isDark ? DarkGlassTintBase : LightGlassTintBase;
        byte alpha = (byte)Math.Round(Math.Clamp(s.TintOpacity, 0.0, 1.0) * 255.0);

        resources["Blur.Glass.Radius"] = s.BlurRadius;
        resources["Brush.Glass.Fill"] = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        resources["Opacity.Glass.SpecularBorder"] = Math.Clamp(s.SpecularBorderOpacity, 0.0, 1.0);
        resources["Opacity.Glass.HairlineBorder"] = Math.Clamp(s.HairlineBorderOpacity, 0.0, 1.0);
        resources["Opacity.AmbientTint"] = s.IsAmbientTintEnabled ? Math.Clamp(s.AmbientTintOpacity, 0.0, 1.0) : 0.0;
    }

    private static Color ToAvaloniaColor(RgbColor rgb, byte alpha = 255) =>
        Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
}

// TODO: Temporary glass & ambient tuner — remove once values are finalized.
public readonly record struct GlassTuningState(
    double BlurRadius,
    double TintOpacity,
    double SpecularBorderOpacity,
    double HairlineBorderOpacity,
    bool IsAmbientTintEnabled,
    double AmbientTintOpacity);
