using System.Globalization;

namespace Miharu.Core.Theming;

/// <summary>
/// Pure .NET 11 adaptive color calculator that transforms a global accent or cover-extracted dominant color
/// into a WCAG AA contrast-safe accent and ambient canvas tint palette for Light and Dark modes.
/// </summary>
public static class AdaptiveColorCalculator
{
    /// <summary>
    /// Default fallback accent color (Sky Light).
    /// </summary>
    public const string DefaultAccentHex = "#5B9BD5";

    /// <summary>
    /// Legacy v0.1.2 default accent color (Indigo), migrated automatically to <see cref="DefaultAccentHex"/>.
    /// </summary>
    public const string LegacyDefaultAccentHex = "#6366F1";

    /// <summary>
    /// Minimum WCAG AA contrast ratio for interactive accents and text on accent surfaces.
    /// </summary>
    public const double MinimumContrastRatio = 4.5;

    /// <summary>
    /// Reference canvas base color for Light theme contrast calculations (<c>#F5F6FA</c>).
    /// </summary>
    public static readonly RgbColor LightCanvasBase = new(0xF5, 0xF6, 0xFA);

    /// <summary>
    /// Reference canvas base color for Dark theme contrast calculations (<c>#111318</c>).
    /// </summary>
    public static readonly RgbColor DarkCanvasBase = new(0x11, 0x13, 0x18);

    /// <summary>
    /// Light foreground candidate for text rendered on accent surfaces (<c>#F8FAFC</c>).
    /// </summary>
    public static readonly RgbColor LightTextCandidate = new(0xF8, 0xFA, 0xFC);

    /// <summary>
    /// Dark foreground candidate for text rendered on accent surfaces (<c>#0F172A</c>).
    /// </summary>
    public static readonly RgbColor DarkTextCandidate = new(0x0F, 0x17, 0x2A);

    /// <summary>
    /// Attempts to parse a <c>#RRGGBB</c> or <c>RRGGBB</c> hex color string.
    /// </summary>
    public static bool TryParseHex(string? hex, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
        {
            span = span[1..];
        }

        if (span.Length != 6)
        {
            return false;
        }

        if (!byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return false;
        }

        color = new RgbColor(r, g, b);
        return true;
    }

    /// <summary>
    /// Computes WCAG 2.1 relative luminance in the range <c>[0.0, 1.0]</c>.
    /// </summary>
    public static double GetRelativeLuminance(RgbColor color)
    {
        double r = LinearizeChannel(color.R / 255.0);
        double g = LinearizeChannel(color.G / 255.0);
        double b = LinearizeChannel(color.B / 255.0);
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
    }

    /// <summary>
    /// Computes WCAG 2.1 contrast ratio in the range <c>[1.0, 21.0]</c>.
    /// </summary>
    public static double GetContrastRatio(RgbColor a, RgbColor b)
    {
        double lumA = GetRelativeLuminance(a);
        double lumB = GetRelativeLuminance(b);
        double lighter = Math.Max(lumA, lumB);
        double darker = Math.Min(lumA, lumB);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// Builds a contrast-clamped adaptive accent and ambient tint palette for the given hex color and theme polarity.
    /// </summary>
    public static AdaptiveAccentPalette BuildPalette(
        string? sourceHex,
        bool isDarkTheme,
        string fallbackHex = DefaultAccentHex)
    {
        if (!TryParseHex(sourceHex, out RgbColor source))
        {
            if (!TryParseHex(fallbackHex, out source))
            {
                source = new RgbColor(0x5B, 0x9B, 0xD5);
            }
        }

        (double hue, double saturation, double lightness) = RgbToHsl(source);

        // Preserve neutral monochrome accents while keeping chromatic accents balanced.
        double clampedSat = saturation < 0.08
            ? saturation
            : Math.Clamp(saturation, 0.35, isDarkTheme ? 0.78 : 0.75);

        double initialLightness = isDarkTheme
            ? Math.Clamp(lightness, 0.58, 0.76)
            : Math.Clamp(lightness, 0.32, 0.48);

        RgbColor canvas = isDarkTheme ? DarkCanvasBase : LightCanvasBase;
        double adjustedLightness = ClampLightnessForContrast(hue, clampedSat, initialLightness, canvas, isDarkTheme);
        RgbColor accentPrimary = HslToRgb(hue, clampedSat, adjustedLightness);

        RgbColor textOnAccent = PickBestTextColor(accentPrimary);

        RgbColor accentHover = HslToRgb(
            hue,
            clampedSat,
            Math.Clamp(adjustedLightness + (isDarkTheme ? 0.06 : -0.05), 0.12, 0.90));

        RgbColor accentPressed = HslToRgb(
            hue,
            clampedSat,
            Math.Clamp(adjustedLightness + (isDarkTheme ? -0.06 : -0.10), 0.08, 0.86));

        RgbColor accentSubtle = accentPrimary;
        byte accentSubtleAlpha = isDarkTheme ? (byte)0x2E : (byte)0x1F;

        // Soft, slightly desaturated ambient tint for the canvas backdrop wash.
        double ambientSat = saturation < 0.08 ? saturation : Math.Clamp(saturation * 0.75, 0.25, 0.65);
        double ambientLightness = isDarkTheme ? 0.56 : 0.52;
        RgbColor ambientTint = HslToRgb(hue, ambientSat, ambientLightness);
        byte ambientTintAlpha = isDarkTheme ? (byte)0x24 : (byte)0x1A;

        return new AdaptiveAccentPalette(
            Source: source,
            IsDarkTheme: isDarkTheme,
            AccentPrimary: accentPrimary,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentSubtle: accentSubtle,
            AccentSubtleAlpha: accentSubtleAlpha,
            TextOnAccent: textOnAccent,
            AmbientTint: ambientTint,
            AmbientTintAlpha: ambientTintAlpha);
    }

    /// <summary>
    /// Builds an adaptive accent and ambient tint palette that preserves the exact curated
    /// Light or Dark preset hex as <see cref="AdaptiveAccentPalette.AccentPrimary"/> while deriving
    /// balanced hover, pressed, subtle surface, text-on-accent, and ambient wash tokens.
    /// </summary>
    public static AdaptiveAccentPalette BuildCuratedPalette(
        string? exactPrimaryHex,
        bool isDarkTheme,
        string fallbackHex = DefaultAccentHex)
    {
        if (!TryParseHex(exactPrimaryHex, out RgbColor accentPrimary))
        {
            if (!TryParseHex(fallbackHex, out accentPrimary))
            {
                accentPrimary = new RgbColor(0x5B, 0x9B, 0xD5);
            }
        }

        (double hue, double saturation, double lightness) = RgbToHsl(accentPrimary);

        RgbColor textOnAccent = PickBestTextColor(accentPrimary);

        RgbColor accentHover = HslToRgb(
            hue,
            saturation,
            Math.Clamp(lightness + (isDarkTheme ? 0.06 : -0.06), 0.12, 0.94));

        RgbColor accentPressed = HslToRgb(
            hue,
            saturation,
            Math.Clamp(lightness + (isDarkTheme ? -0.07 : -0.11), 0.08, 0.90));

        RgbColor accentSubtle = accentPrimary;
        byte accentSubtleAlpha = isDarkTheme ? (byte)0x2E : (byte)0x1F;

        double ambientSat = saturation < 0.08 ? saturation : Math.Clamp(saturation * 0.85, 0.25, 0.72);
        double ambientLightness = isDarkTheme ? 0.62 : 0.56;
        RgbColor ambientTint = HslToRgb(hue, ambientSat, ambientLightness);
        byte ambientTintAlpha = isDarkTheme ? (byte)0x24 : (byte)0x1A;

        return new AdaptiveAccentPalette(
            Source: accentPrimary,
            IsDarkTheme: isDarkTheme,
            AccentPrimary: accentPrimary,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentSubtle: accentSubtle,
            AccentSubtleAlpha: accentSubtleAlpha,
            TextOnAccent: textOnAccent,
            AmbientTint: ambientTint,
            AmbientTintAlpha: ambientTintAlpha);
    }

    private static double ClampLightnessForContrast(
        double hue,
        double saturation,
        double lightness,
        RgbColor canvas,
        bool isDarkTheme)
    {
        double candidateLightness = lightness;
        double step = isDarkTheme ? 0.015 : -0.015;

        for (int i = 0; i < 60; i++)
        {
            RgbColor candidate = HslToRgb(hue, saturation, candidateLightness);
            double canvasContrast = GetContrastRatio(candidate, canvas);
            double textContrast = Math.Max(
                GetContrastRatio(candidate, LightTextCandidate),
                GetContrastRatio(candidate, DarkTextCandidate));

            if (canvasContrast >= MinimumContrastRatio && textContrast >= MinimumContrastRatio)
            {
                return candidateLightness;
            }

            double next = candidateLightness + step;
            if (next is < 0.05 or > 0.95)
            {
                break;
            }

            candidateLightness = next;
        }

        return candidateLightness;
    }

    private static RgbColor PickBestTextColor(RgbColor background)
    {
        double lightContrast = GetContrastRatio(background, LightTextCandidate);
        double darkContrast = GetContrastRatio(background, DarkTextCandidate);
        return lightContrast >= darkContrast ? LightTextCandidate : DarkTextCandidate;
    }

    private static double LinearizeChannel(double channel) =>
        channel <= 0.03928
            ? channel / 12.92
            : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private static (double Hue, double Saturation, double Lightness) RgbToHsl(RgbColor color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double lightness = (max + min) / 2.0;

        if (delta < 1e-6)
        {
            return (0.0, 0.0, lightness);
        }

        double saturation = lightness > 0.5
            ? delta / (2.0 - max - min)
            : delta / (max + min);

        double hue;
        if (Math.Abs(max - r) < 1e-6)
        {
            hue = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        }
        else if (Math.Abs(max - g) < 1e-6)
        {
            hue = ((b - r) / delta) + 2.0;
        }
        else
        {
            hue = ((r - g) / delta) + 4.0;
        }

        hue /= 6.0;
        return (hue, saturation, lightness);
    }

    private static RgbColor HslToRgb(double hue, double saturation, double lightness)
    {
        if (saturation <= 1e-6)
        {
            byte gray = ToByte(lightness);
            return new RgbColor(gray, gray, gray);
        }

        double q = lightness < 0.5
            ? lightness * (1.0 + saturation)
            : lightness + saturation - (lightness * saturation);
        double p = (2.0 * lightness) - q;

        double r = HueToChannel(p, q, hue + (1.0 / 3.0));
        double g = HueToChannel(p, q, hue);
        double b = HueToChannel(p, q, hue - (1.0 / 3.0));

        return new RgbColor(ToByte(r), ToByte(g), ToByte(b));
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0.0)
        {
            t += 1.0;
        }

        if (t > 1.0)
        {
            t -= 1.0;
        }

        if (t < 1.0 / 6.0)
        {
            return p + ((q - p) * 6.0 * t);
        }

        if (t < 0.5)
        {
            return q;
        }

        if (t < 2.0 / 3.0)
        {
            return p + ((q - p) * ((2.0 / 3.0) - t) * 6.0);
        }

        return p;
    }

    private static byte ToByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);
}
