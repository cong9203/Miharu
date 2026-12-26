namespace Miharu.Core.Theming;

/// <summary>
/// Pure RGB color value used for UI-agnostic adaptive color calculations.
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    /// <summary>
    /// Formats this color as an uppercase <c>#RRGGBB</c> hexadecimal string.
    /// </summary>
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// Contrast-clamped accent and ambient tint palette derived for a specific theme polarity.
/// </summary>
public sealed record AdaptiveAccentPalette(
    RgbColor Source,
    bool IsDarkTheme,
    RgbColor AccentPrimary,
    RgbColor AccentHover,
    RgbColor AccentPressed,
    RgbColor AccentSubtle,
    byte AccentSubtleAlpha,
    RgbColor TextOnAccent,
    RgbColor AmbientTint,
    byte AmbientTintAlpha);
