using Miharu.Core.Theming;
using Xunit;

namespace Miharu.Core.Tests;

public sealed class AdaptiveColorCalculatorTests
{
    [Theory]
    [InlineData("#6366F1", 0x63, 0x66, 0xF1)]
    [InlineData("6366f1", 0x63, 0x66, 0xF1)]
    [InlineData("  #0D9488  ", 0x0D, 0x94, 0x88)]
    public void TryParseHex_ValidStrings_ParsesCorrectRgb(string input, byte r, byte g, byte b)
    {
        bool parsed = AdaptiveColorCalculator.TryParseHex(input, out RgbColor color);

        Assert.True(parsed);
        Assert.Equal(new RgbColor(r, g, b), color);
        Assert.Equal($"#{r:X2}{g:X2}{b:X2}", color.ToHex());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("#12345678")]
    public void TryParseHex_InvalidStrings_ReturnsFalse(string? input)
    {
        Assert.False(AdaptiveColorCalculator.TryParseHex(input, out _));
    }

    [Fact]
    public void GetContrastRatio_BlackAndWhite_IsTwentyOneToOne()
    {
        double ratio = AdaptiveColorCalculator.GetContrastRatio(
            new RgbColor(0, 0, 0),
            new RgbColor(255, 255, 255));

        Assert.InRange(ratio, 20.9, 21.1);
    }

    [Theory]
    [InlineData("#6366F1", false)]
    [InlineData("#6366F1", true)]
    [InlineData("#000000", false)]
    [InlineData("#000000", true)]
    [InlineData("#FFFFFF", false)]
    [InlineData("#FFFFFF", true)]
    [InlineData("#FFFF00", false)]
    [InlineData("#FFFF00", true)]
    [InlineData("#00FF00", false)]
    [InlineData("#00FF00", true)]
    [InlineData("#E11D48", false)]
    [InlineData("#E11D48", true)]
    [InlineData("#0D9488", false)]
    [InlineData("#0D9488", true)]
    public void BuildPalette_ExtremeAndPresetColors_MeetsWcagAAContrast(string sourceHex, bool isDarkTheme)
    {
        AdaptiveAccentPalette palette = AdaptiveColorCalculator.BuildPalette(sourceHex, isDarkTheme);
        RgbColor canvas = isDarkTheme
            ? AdaptiveColorCalculator.DarkCanvasBase
            : AdaptiveColorCalculator.LightCanvasBase;

        double canvasContrast = AdaptiveColorCalculator.GetContrastRatio(palette.AccentPrimary, canvas);
        double textContrast = AdaptiveColorCalculator.GetContrastRatio(palette.AccentPrimary, palette.TextOnAccent);

        Assert.True(
            canvasContrast >= AdaptiveColorCalculator.MinimumContrastRatio,
            $"Expected canvas contrast >= 4.5 for {sourceHex} (dark={isDarkTheme}), got {canvasContrast:F2}");

        Assert.True(
            textContrast >= AdaptiveColorCalculator.MinimumContrastRatio,
            $"Expected text-on-accent contrast >= 4.5 for {sourceHex} (dark={isDarkTheme}), got {textContrast:F2}");

        Assert.NotEqual(palette.AccentPrimary, palette.AccentHover);
        Assert.NotEqual(palette.AccentPrimary, palette.AccentPressed);
        Assert.True(palette.AmbientTintAlpha > 0);
    }

    [Fact]
    public void BuildPalette_InvalidSource_FallsBackToDefaultAccent()
    {
        AdaptiveAccentPalette fallback = AdaptiveColorCalculator.BuildPalette(
            AdaptiveColorCalculator.DefaultAccentHex,
            isDarkTheme: true);
        AdaptiveAccentPalette invalid = AdaptiveColorCalculator.BuildPalette(
            "not-a-color",
            isDarkTheme: true);

        Assert.Equal(fallback, invalid);
    }

    [Theory]
    [InlineData("#5B9BD5", false)]
    [InlineData("#94C2EE", true)]
    [InlineData("#74A882", false)]
    [InlineData("#ABD0B3", true)]
    [InlineData("#55B0A3", false)]
    [InlineData("#9EDDD3", true)]
    [InlineData("#9A86D1", false)]
    [InlineData("#C3B6E8", true)]
    [InlineData("#D9829A", false)]
    [InlineData("#EFB6C6", true)]
    [InlineData("#E8936F", false)]
    [InlineData("#F6C3AD", true)]
    [InlineData("#D4AC4E", false)]
    [InlineData("#F0D79C", true)]
    public void BuildCuratedPalette_PreservesExactPrimaryHexAndDerivesStates(string hex, bool isDarkTheme)
    {
        AdaptiveAccentPalette palette = AdaptiveColorCalculator.BuildCuratedPalette(hex, isDarkTheme);

        Assert.Equal(hex, palette.AccentPrimary.ToHex());
        Assert.NotEqual(palette.AccentPrimary, palette.AccentHover);
        Assert.NotEqual(palette.AccentPrimary, palette.AccentPressed);
        Assert.True(palette.AmbientTintAlpha > 0);
        Assert.True(AdaptiveColorCalculator.GetContrastRatio(palette.AccentPrimary, palette.TextOnAccent) >= 2.5);
    }
}
