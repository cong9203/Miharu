using Miharu.Core.Abstractions;
using SkiaSharp;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Extracts a contrast-safe adaptive dominant accent color (<c>#RRGGBB</c>) from a cover image by
/// downsampling, filtering near-black/near-white/desaturated pixels, clustering by hue, and clamping HSL bounds.
/// </summary>
public sealed class SkiaDominantColorExtractor : IDominantColorExtractor
{
    private const int HueBucketCount = 24;
    private const float BucketWidthDegrees = 360f / HueBucketCount;
    private const float MinSaturation = 16f;
    private const float MinLightness = 15f;
    private const float MaxLightness = 88f;
    private const float ClampedMinSaturation = 30f;
    private const float ClampedMaxSaturation = 75f;
    private const float ClampedMinLightness = 38f;
    private const float ClampedMaxLightness = 58f;

    private static readonly SKSamplingOptions DownsampleOptions = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly SkiaPageDecoder _decoder;
    private readonly CoverPipelineOptions _options;

    public SkiaDominantColorExtractor(
        SkiaPageDecoder? decoder = null,
        CoverPipelineOptions? options = null)
    {
        _decoder = decoder ?? new SkiaPageDecoder();
        _options = options ?? CoverPipelineOptions.Default;
    }

    /// <inheritdoc />
    public string ExtractDominantColorHex(Stream imageStream)
    {
        ArgumentNullException.ThrowIfNull(imageStream);

        using var bitmap = _decoder.DecodeScaledBitmap(
            imageStream,
            _options.ColorSampleSize,
            _options.ColorSampleSize);

        return ExtractDominantColorHex(bitmap);
    }

    /// <summary>
    /// Extracts the dominant color hex string from an already-decoded <see cref="SKBitmap"/>.
    /// Does not dispose the caller's bitmap.
    /// </summary>
    public string ExtractDominantColorHex(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        if (bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return _options.NeutralFallbackHex;
        }

        SKBitmap? temporary = null;
        try
        {
            var sample = bitmap;
            var maxDim = Math.Max(1, _options.ColorSampleSize);
            if (bitmap.Width > maxDim || bitmap.Height > maxDim)
            {
                var scale = MathF.Min((float)maxDim / bitmap.Width, (float)maxDim / bitmap.Height);
                var info = new SKImageInfo(
                    Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
                    Math.Max(1, (int)Math.Round(bitmap.Height * scale)),
                    SKColorType.Rgba8888,
                    SKAlphaType.Premul);

                temporary = bitmap.Resize(info, DownsampleOptions);
                if (temporary is not null)
                {
                    sample = temporary;
                }
            }

            return ComputeDominantColor(sample);
        }
        finally
        {
            temporary?.Dispose();
        }
    }

    private string ComputeDominantColor(SKBitmap sample)
    {
        Span<float> totalWeights = stackalloc float[HueBucketCount];
        Span<float> cosSums = stackalloc float[HueBucketCount];
        Span<float> sinSums = stackalloc float[HueBucketCount];
        Span<float> satSums = stackalloc float[HueBucketCount];
        Span<float> lumSums = stackalloc float[HueBucketCount];

        var width = sample.Width;
        var height = sample.Height;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixel = sample.GetPixel(x, y);
                if (pixel.Alpha < 128)
                {
                    continue;
                }

                pixel.ToHsl(out var hue, out var saturation, out var lightness);
                if (saturation < MinSaturation || lightness < MinLightness || lightness > MaxLightness)
                {
                    continue;
                }

                var weight = (saturation / 100f) * (1f - MathF.Abs(lightness - 50f) / 50f);
                if (weight <= 0f)
                {
                    continue;
                }

                var normalizedHue = ((hue % 360f) + 360f) % 360f;
                var bucket = (int)(normalizedHue / BucketWidthDegrees) % HueBucketCount;
                var radians = normalizedHue * (MathF.PI / 180f);

                totalWeights[bucket] += weight;
                cosSums[bucket] += MathF.Cos(radians) * weight;
                sinSums[bucket] += MathF.Sin(radians) * weight;
                satSums[bucket] += saturation * weight;
                lumSums[bucket] += lightness * weight;
            }
        }

        var winningBucket = -1;
        var bestWeight = 0f;
        for (var i = 0; i < HueBucketCount; i++)
        {
            if (totalWeights[i] > bestWeight)
            {
                bestWeight = totalWeights[i];
                winningBucket = i;
            }
        }

        if (winningBucket < 0 || bestWeight <= 0f)
        {
            return _options.NeutralFallbackHex;
        }

        var avgHueRadians = MathF.Atan2(sinSums[winningBucket], cosSums[winningBucket]);
        var avgHue = ((avgHueRadians * (180f / MathF.PI)) + 360f) % 360f;
        var avgSat = Math.Clamp(satSums[winningBucket] / bestWeight, ClampedMinSaturation, ClampedMaxSaturation);
        var avgLum = Math.Clamp(lumSums[winningBucket] / bestWeight, ClampedMinLightness, ClampedMaxLightness);

        var color = SKColor.FromHsl(avgHue, avgSat, avgLum, 255);
        return $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
    }
}
