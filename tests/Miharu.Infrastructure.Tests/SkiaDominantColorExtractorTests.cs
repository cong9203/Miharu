using Miharu.Infrastructure.Imaging;
using SkiaSharp;

namespace Miharu.Infrastructure.Tests;

public sealed class SkiaDominantColorExtractorTests
{
    private readonly SkiaDominantColorExtractor _extractor = new();

    [Fact]
    public void ExtractDominantColorHex_VibrantSolidColors_ReturnsHueAccurateClampedHex()
    {
        using var redStream = CreateSolidPngStream(120, 180, new SKColor(235, 30, 40));
        using var blueStream = CreateSolidPngStream(120, 180, new SKColor(25, 95, 240));
        using var greenStream = CreateSolidPngStream(120, 180, new SKColor(30, 200, 80));

        var redHex = _extractor.ExtractDominantColorHex(redStream);
        var blueHex = _extractor.ExtractDominantColorHex(blueStream);
        var greenHex = _extractor.ExtractDominantColorHex(greenStream);

        AssertValidClampedAccent(redHex);
        AssertValidClampedAccent(blueHex);
        AssertValidClampedAccent(greenHex);

        var red = SKColor.Parse(redHex);
        var blue = SKColor.Parse(blueHex);
        var green = SKColor.Parse(greenHex);

        Assert.True(red.Red > red.Green && red.Red > red.Blue, $"Expected red-dominant color, got {redHex}");
        Assert.True(blue.Blue > blue.Red && blue.Blue > blue.Green, $"Expected blue-dominant color, got {blueHex}");
        Assert.True(green.Green > green.Red && green.Green > green.Blue, $"Expected green-dominant color, got {greenHex}");
    }

    [Fact]
    public void ExtractDominantColorHex_DarkAndWhiteBorderWithVibrantCenter_IgnoresNeutralBorders()
    {
        using var bitmap = new SKBitmap(200, 300, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            // White outer frame + near-black inner frame surrounding a vibrant teal center.
            canvas.Clear(SKColors.White);
            using var darkPaint = new SKPaint { Color = new SKColor(12, 12, 12) };
            canvas.DrawRect(20, 20, 160, 260, darkPaint);
            using var tealPaint = new SKPaint { Color = new SKColor(20, 180, 190) };
            canvas.DrawRect(70, 100, 60, 100, tealPaint);
        }

        var hex = _extractor.ExtractDominantColorHex(bitmap);
        AssertValidClampedAccent(hex);

        var color = SKColor.Parse(hex);
        Assert.True(color.Blue > color.Red && color.Green > color.Red, $"Expected cyan/teal accent, got {hex}");
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(128, 128, 128)]
    public void ExtractDominantColorHex_MonochromeOrGrayscale_ReturnsNeutralFallback(byte r, byte g, byte b)
    {
        using var stream = CreateSolidPngStream(100, 100, new SKColor(r, g, b));
        var hex = _extractor.ExtractDominantColorHex(stream);
        Assert.Equal(CoverPipelineOptions.Default.NeutralFallbackHex, hex);
    }

    private static void AssertValidClampedAccent(string hex)
    {
        Assert.Matches("^#[0-9A-F]{6}$", hex);
        var color = SKColor.Parse(hex);
        color.ToHsl(out _, out var saturation, out var lightness);
        Assert.InRange(saturation, 28f, 77f);
        Assert.InRange(lightness, 36f, 60f);
    }

    private static MemoryStream CreateSolidPngStream(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var ms = new MemoryStream();
        data.SaveTo(ms);
        ms.Position = 0;
        return ms;
    }
}
