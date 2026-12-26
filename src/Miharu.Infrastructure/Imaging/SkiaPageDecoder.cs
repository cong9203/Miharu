using SkiaSharp;

namespace Miharu.Infrastructure.Imaging;

/// <summary>
/// Decodes image streams into deterministically disposable <see cref="SKBitmap"/> or <see cref="SKImage"/> instances
/// using <see cref="SKCodec"/> scaled decoding and modern <see cref="SKSamplingOptions"/> (zero obsolete APIs).
/// </summary>
public sealed class SkiaPageDecoder
{
    private static readonly SKSamplingOptions HighQualitySampling = new(SKCubicResampler.Mitchell);

    /// <summary>
    /// Decodes an image stream into an <see cref="SKBitmap"/> scaled down to fit within optional bounds
    /// while preserving aspect ratio. Never upscales. Caller owns and must dispose the returned bitmap.
    /// </summary>
    public SKBitmap DecodeScaledBitmap(Stream stream, int? maxWidth = null, int? maxHeight = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var data = SKData.Create(stream);
        if (data is null || data.IsEmpty)
        {
            throw new InvalidDataException("Image stream is empty or unreadable.");
        }

        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            throw new InvalidDataException("Unsupported or corrupt image stream.");
        }

        var origin = codec.EncodedOrigin;
        var swapsAxes = OriginSwapsAxes(origin);
        var sourceWidth = swapsAxes ? codec.Info.Height : codec.Info.Width;
        var sourceHeight = swapsAxes ? codec.Info.Width : codec.Info.Height;

        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            throw new InvalidDataException("Image reports invalid dimensions.");
        }

        var desiredScale = ComputeFitScale(sourceWidth, sourceHeight, maxWidth, maxHeight);
        var targetWidth = Math.Max(1, (int)Math.Round(sourceWidth * desiredScale));
        var targetHeight = Math.Max(1, (int)Math.Round(sourceHeight * desiredScale));

        var decoded = DecodeWithCodecScaling(codec, desiredScale);
        try
        {
            var oriented = ApplyEncodedOrigin(decoded, origin);
            if (!ReferenceEquals(oriented, decoded))
            {
                decoded.Dispose();
                decoded = oriented;
            }

            if (decoded.Width == targetWidth && decoded.Height == targetHeight)
            {
                var result = decoded;
                decoded = null!;
                return result;
            }

            var targetInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            var resized = decoded.Resize(targetInfo, HighQualitySampling);
            if (resized is null)
            {
                throw new InvalidOperationException("Failed to resize decoded image bitmap.");
            }

            return resized;
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    /// <summary>
    /// Decodes an image stream directly into an immutable <see cref="SKImage"/> suitable for zero-copy rendering.
    /// Caller owns and must dispose the returned image.
    /// </summary>
    public SKImage DecodeImage(Stream stream, int? maxWidth = null, int? maxHeight = null)
    {
        using var bitmap = DecodeScaledBitmap(stream, maxWidth, maxHeight);
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap)
            ?? throw new InvalidOperationException("Failed to create SKImage from decoded bitmap.");
    }

    private static SKBitmap DecodeWithCodecScaling(SKCodec codec, float desiredScale)
    {
        var codecWidth = codec.Info.Width;
        var codecHeight = codec.Info.Height;
        var baseInfo = new SKImageInfo(codecWidth, codecHeight, SKColorType.Rgba8888, SKAlphaType.Premul);

        if (desiredScale < 0.999f)
        {
            var scaledSize = codec.GetScaledDimensions(desiredScale);
            if (scaledSize.Width > 0 && scaledSize.Height > 0 &&
                (scaledSize.Width < codecWidth || scaledSize.Height < codecHeight))
            {
                var scaledInfo = new SKImageInfo(scaledSize.Width, scaledSize.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                var scaledBitmap = new SKBitmap(scaledInfo);
                var scaledResult = codec.GetPixels(scaledInfo, scaledBitmap.GetPixels());
                if (scaledResult is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                {
                    return scaledBitmap;
                }

                scaledBitmap.Dispose();
            }
        }

        var fullBitmap = new SKBitmap(baseInfo);
        var fullResult = codec.GetPixels(baseInfo, fullBitmap.GetPixels());
        if (fullResult is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            fullBitmap.Dispose();
            throw new InvalidDataException($"Failed to decode image pixels (codec result: {fullResult}).");
        }

        return fullBitmap;
    }

    private static bool OriginSwapsAxes(SKEncodedOrigin origin) => origin is
        SKEncodedOrigin.LeftTop or
        SKEncodedOrigin.RightTop or
        SKEncodedOrigin.RightBottom or
        SKEncodedOrigin.LeftBottom;

    private static SKBitmap ApplyEncodedOrigin(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return source;
        }

        var swapsAxes = OriginSwapsAxes(origin);
        var width = swapsAxes ? source.Height : source.Width;
        var height = swapsAxes ? source.Width : source.Height;

        var info = new SKImageInfo(width, height, source.ColorType, source.AlphaType);
        var rotated = new SKBitmap(info);
        try
        {
            using var canvas = new SKCanvas(rotated);
            canvas.Clear(SKColors.Transparent);

            switch (origin)
            {
                case SKEncodedOrigin.TopRight:
                    canvas.Scale(-1, 1, width / 2f, height / 2f);
                    break;
                case SKEncodedOrigin.BottomRight:
                    canvas.RotateDegrees(180, width / 2f, height / 2f);
                    break;
                case SKEncodedOrigin.BottomLeft:
                    canvas.Scale(1, -1, width / 2f, height / 2f);
                    break;
                case SKEncodedOrigin.LeftTop:
                    canvas.Scale(-1, 1);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightTop:
                    canvas.Translate(width, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightBottom:
                    canvas.Translate(width, height);
                    canvas.RotateDegrees(90);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.LeftBottom:
                    canvas.Translate(0, height);
                    canvas.RotateDegrees(-90);
                    break;
            }

            canvas.DrawBitmap(source, 0, 0);
            canvas.Flush();
            return rotated;
        }
        catch
        {
            rotated.Dispose();
            throw;
        }
    }

    private static float ComputeFitScale(int width, int height, int? maxWidth, int? maxHeight)
    {
        var scale = 1f;

        if (maxWidth is > 0 && width > maxWidth.Value)
        {
            scale = MathF.Min(scale, (float)maxWidth.Value / width);
        }

        if (maxHeight is > 0 && height > maxHeight.Value)
        {
            scale = MathF.Min(scale, (float)maxHeight.Value / height);
        }

        return scale;
    }
}
