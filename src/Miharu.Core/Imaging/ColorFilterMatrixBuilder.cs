using Miharu.Core.Models;

namespace Miharu.Core.Imaging;

/// <summary>
/// Composes a single 4x5 row-major color matrix (<see cref="float"/>[20]) for GPU-side
/// <c>SKColorFilter.CreateColorMatrix</c> from <see cref="ReaderColorFilterSettings"/>.
/// Uses normalized <c>0..1</c> translation values in the 5th column (SkiaSharp 3.x convention).
/// </summary>
public static class ColorFilterMatrixBuilder
{
    private const float LumR = 0.2126f;
    private const float LumG = 0.7152f;
    private const float LumB = 0.0722f;

    /// <summary>
    /// Builds a composed 20-element color matrix, or returns <see langword="null"/> when
    /// <paramref name="settings"/> is neutral so the renderer skips color-filter overhead completely.
    /// </summary>
    public static float[]? BuildMatrix(ReaderColorFilterSettings? settings)
    {
        if (settings is null)
        {
            return null;
        }

        ReaderColorFilterSettings clean = settings.Sanitize();
        if (clean.IsIdentity)
        {
            return null;
        }

        float[] matrix = CreateIdentity();

        // 1. Hue rotation (luminance-preserving W3C feColorMatrix)
        if (Math.Abs(clean.Hue) >= 0.001)
        {
            matrix = Multiply(CreateHueMatrix((float)clean.Hue), matrix);
        }

        // 2. Saturation
        if (Math.Abs(clean.Saturation) >= 0.001)
        {
            float saturationFactor = (float)Math.Clamp(1.0 + (clean.Saturation / 100.0), 0.0, 2.0);
            matrix = Multiply(CreateSaturationMatrix(saturationFactor), matrix);
        }

        // 3. Sepia blend
        if (clean.Sepia >= 0.001)
        {
            float amount = (float)Math.Clamp(clean.Sepia / 100.0, 0.0, 1.0);
            matrix = Multiply(CreateSepiaMatrix(amount), matrix);
        }

        // 4. B/W Filter (forces Rec.709 luminance grayscale)
        if (clean.IsGrayscale)
        {
            matrix = Multiply(CreateGrayscaleMatrix(), matrix);
        }

        // 5. Contrast (pivoted around mid-gray 0.5 so B/W + Contrast works intuitively)
        if (Math.Abs(clean.Contrast) >= 0.001)
        {
            float contrastFactor = (float)Math.Clamp(1.0 + (clean.Contrast / 100.0), 0.5, 2.0);
            matrix = Multiply(CreateContrastMatrix(contrastFactor), matrix);
        }

        // 6. Brightness (normalized 0..1 additive offset)
        if (Math.Abs(clean.Brightness) >= 0.001)
        {
            float offset = (float)Math.Clamp(clean.Brightness / 100.0, -0.5, 0.5);
            matrix = Multiply(CreateBrightnessMatrix(offset), matrix);
        }

        // Guarantee alpha channel remains strictly untouched.
        matrix[15] = 0f;
        matrix[16] = 0f;
        matrix[17] = 0f;
        matrix[18] = 1f;
        matrix[19] = 0f;

        return matrix;
    }

    public static float[] CreateIdentity() =>
    [
        1f, 0f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f, 0f,
        0f, 0f, 1f, 0f, 0f,
        0f, 0f, 0f, 1f, 0f
    ];

    private static float[] CreateGrayscaleMatrix() =>
    [
        LumR, LumG, LumB, 0f, 0f,
        LumR, LumG, LumB, 0f, 0f,
        LumR, LumG, LumB, 0f, 0f,
        0f,   0f,   0f,   1f, 0f
    ];

    private static float[] CreateSaturationMatrix(float s)
    {
        float inv = 1f - s;
        float r = inv * LumR;
        float g = inv * LumG;
        float b = inv * LumB;

        return
        [
            r + s, g,     b,     0f, 0f,
            r,     g + s, b,     0f, 0f,
            r,     g,     b + s, 0f, 0f,
            0f,    0f,    0f,    1f, 0f
        ];
    }

    private static float[] CreateSepiaMatrix(float t)
    {
        float inv = 1f - t;
        return
        [
            inv + (0.393f * t), 0.769f * t,         0.189f * t,         0f, 0f,
            0.349f * t,         inv + (0.686f * t), 0.168f * t,         0f, 0f,
            0.272f * t,         0.534f * t,         inv + (0.131f * t), 0f, 0f,
            0f,                 0f,                 0f,                 1f, 0f
        ];
    }

    private static float[] CreateHueMatrix(float degrees)
    {
        float radians = degrees * (MathF.PI / 180f);
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);

        return
        [
            0.213f + (0.787f * cos) - (0.213f * sin), 0.715f - (0.715f * cos) - (0.715f * sin), 0.072f - (0.072f * cos) + (0.928f * sin), 0f, 0f,
            0.213f - (0.213f * cos) + (0.143f * sin), 0.715f + (0.285f * cos) + (0.140f * sin), 0.072f - (0.072f * cos) - (0.283f * sin), 0f, 0f,
            0.213f - (0.213f * cos) - (0.787f * sin), 0.715f - (0.715f * cos) + (0.715f * sin), 0.072f + (0.928f * cos) + (0.072f * sin), 0f, 0f,
            0f,                                        0f,                                        0f,                                        1f, 0f
        ];
    }

    private static float[] CreateContrastMatrix(float c)
    {
        float t = 0.5f * (1f - c);
        return
        [
            c,  0f, 0f, 0f, t,
            0f, c,  0f, 0f, t,
            0f, 0f, c,  0f, t,
            0f, 0f, 0f, 1f, 0f
        ];
    }

    private static float[] CreateBrightnessMatrix(float offset) =>
    [
        1f, 0f, 0f, 0f, offset,
        0f, 1f, 0f, 0f, offset,
        0f, 0f, 1f, 0f, offset,
        0f, 0f, 0f, 1f, 0f
    ];

    /// <summary>
    /// Computes <c>next * current</c> (applies <paramref name="current"/> first, then <paramref name="next"/>).
    /// </summary>
    private static float[] Multiply(float[] next, float[] current)
    {
        var result = new float[20];
        for (int row = 0; row < 4; row++)
        {
            int r = row * 5;
            for (int col = 0; col < 4; col++)
            {
                result[r + col] =
                    (next[r + 0] * current[0 + col]) +
                    (next[r + 1] * current[5 + col]) +
                    (next[r + 2] * current[10 + col]) +
                    (next[r + 3] * current[15 + col]);
            }

            result[r + 4] =
                (next[r + 0] * current[4]) +
                (next[r + 1] * current[9]) +
                (next[r + 2] * current[14]) +
                (next[r + 3] * current[19]) +
                next[r + 4];
        }

        return result;
    }
}
