using Miharu.Core.Imaging;
using Miharu.Core.Models;

namespace Miharu.Core.Tests;

public sealed class ColorFilterMatrixBuilderTests
{
    [Fact]
    public void BuildMatrix_DefaultSettings_ReturnsNull()
    {
        Assert.True(ReaderColorFilterSettings.Default.IsIdentity);
        Assert.Null(ColorFilterMatrixBuilder.BuildMatrix(ReaderColorFilterSettings.Default));
        Assert.Null(ColorFilterMatrixBuilder.BuildMatrix(null));
    }

    [Fact]
    public void BuildMatrix_Grayscale_ProducesRec709LuminanceRowsAndPreservesAlpha()
    {
        var settings = new ReaderColorFilterSettings(IsGrayscale: true);
        float[]? matrix = ColorFilterMatrixBuilder.BuildMatrix(settings);

        Assert.NotNull(matrix);
        Assert.Equal(20, matrix.Length);

        // R, G, B rows identical Rec.709 luminance weights
        for (int row = 0; row < 3; row++)
        {
            Assert.Equal(0.2126f, matrix[(row * 5) + 0], precision: 4);
            Assert.Equal(0.7152f, matrix[(row * 5) + 1], precision: 4);
            Assert.Equal(0.0722f, matrix[(row * 5) + 2], precision: 4);
            Assert.Equal(0f, matrix[(row * 5) + 3], precision: 4);
            Assert.Equal(0f, matrix[(row * 5) + 4], precision: 4);
        }

        // Alpha row strictly untouched
        Assert.Equal([0f, 0f, 0f, 1f, 0f], matrix[15..20]);
    }

    [Fact]
    public void BuildMatrix_BrightnessAndContrast_SetNormalizedOffsetsAndPivotAroundMidGray()
    {
        float[]? bright = ColorFilterMatrixBuilder.BuildMatrix(new ReaderColorFilterSettings(Brightness: 25));
        Assert.NotNull(bright);
        Assert.Equal(0.25f, bright[4], precision: 4);
        Assert.Equal(0.25f, bright[9], precision: 4);
        Assert.Equal(0.25f, bright[14], precision: 4);

        float[]? contrast = ColorFilterMatrixBuilder.BuildMatrix(new ReaderColorFilterSettings(Contrast: 50));
        Assert.NotNull(contrast);
        // c = 1.5, offset = 0.5 * (1 - 1.5) = -0.25 => 1.5 * 0.5 - 0.25 == 0.5
        Assert.Equal(1.5f, contrast[0], precision: 4);
        Assert.Equal(-0.25f, contrast[4], precision: 4);
    }

    [Fact]
    public void BuildMatrix_HueAndSepiaAndSaturation_ProduceFiniteAlphaPreservingMatrices()
    {
        var combined = new ReaderColorFilterSettings(
            IsGrayscale: false,
            Brightness: 10,
            Saturation: 35,
            Contrast: 20,
            Sepia: 40,
            Hue: -90);

        float[]? matrix = ColorFilterMatrixBuilder.BuildMatrix(combined);
        Assert.NotNull(matrix);
        Assert.Equal(20, matrix.Length);
        Assert.All(matrix, v => Assert.True(float.IsFinite(v)));
        Assert.Equal([0f, 0f, 0f, 1f, 0f], matrix[15..20]);
    }

    [Fact]
    public void Sanitize_ClampsOutOfRangeAndNaNValues()
    {
        var dirty = new ReaderColorFilterSettings(
            IsGrayscale: true,
            Brightness: 999,
            Saturation: -500,
            Contrast: double.NaN,
            Sepia: -20,
            Hue: 720);

        ReaderColorFilterSettings clean = dirty.Sanitize();
        Assert.True(clean.IsGrayscale);
        Assert.Equal(ReaderColorFilterSettings.MaxBrightness, clean.Brightness);
        Assert.Equal(ReaderColorFilterSettings.MinSaturation, clean.Saturation);
        Assert.Equal(0.0, clean.Contrast);
        Assert.Equal(ReaderColorFilterSettings.MinSepia, clean.Sepia);
        Assert.Equal(ReaderColorFilterSettings.MaxHue, clean.Hue);
    }
}
