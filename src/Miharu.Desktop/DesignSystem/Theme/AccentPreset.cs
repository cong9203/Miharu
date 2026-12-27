namespace Miharu.Desktop.DesignSystem.Theme;

/// <summary>
/// Curated global accent preset selectable in Settings with paired Light and Dark variants.
/// </summary>
public sealed record AccentPreset(string Name, string LightHex, string DarkHex)
{
    /// <summary>
    /// Returns the paired Light or Dark hex color for the current theme polarity.
    /// </summary>
    public string GetHex(bool isDarkTheme) => isDarkTheme ? DarkHex : LightHex;
}
