using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Miharu.Core.Models;
using Miharu.Desktop.ViewModels;
using Miharu.ReadingEngine.Caching;
using Miharu.ReadingEngine.Layout;
using SkiaSharp;

namespace Miharu.Desktop.Reader;

public sealed partial class ReaderCanvas : Control
{
    private readonly record struct PageDrawCommand(
        PageLease<DecodedPage>? Lease,
        SKRect SourceRect,
        SKRect DestRect);

    private sealed class ReaderDrawOperation : ICustomDrawOperation
    {
        private static readonly SKSamplingOptions HighQualitySampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

        private readonly SKColor _backgroundColor;
        private readonly SKColor _placeholderColor;
        private readonly List<PageDrawCommand> _commands;
        private readonly List<PageDrawCommand>? _outgoingCommands;
        private readonly float[]? _colorMatrix;
        private readonly float _outgoingAlpha;
        private readonly float _outgoingOffsetX;
        private readonly float _incomingAlpha;
        private readonly float _incomingOffsetX;
        private int _disposed;

        public ReaderDrawOperation(
            Rect bounds,
            SKColor backgroundColor,
            SKColor placeholderColor,
            List<PageDrawCommand> commands,
            float[]? colorMatrix,
            List<PageDrawCommand>? outgoingCommands = null,
            float outgoingAlpha = 0f,
            float outgoingOffsetX = 0f,
            float incomingAlpha = 1f,
            float incomingOffsetX = 0f)
        {
            Bounds = bounds;
            _backgroundColor = backgroundColor;
            _placeholderColor = placeholderColor;
            _commands = commands;
            _colorMatrix = colorMatrix;
            _outgoingCommands = outgoingCommands;
            _outgoingAlpha = outgoingAlpha;
            _outgoingOffsetX = outgoingOffsetX;
            _incomingAlpha = incomingAlpha;
            _incomingOffsetX = incomingOffsetX;
        }

        public Rect Bounds { get; }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            canvas.Save();
            try
            {
                SKRect clipRect = new(0, 0, (float)Bounds.Width, (float)Bounds.Height);
                canvas.ClipRect(clipRect);
                canvas.Clear(_backgroundColor);

                SKColorFilter? colorFilter = _colorMatrix is not null
                    ? SKColorFilter.CreateColorMatrix(_colorMatrix)
                    : null;

                try
                {
                    if (_outgoingCommands is { Count: > 0 } && _outgoingAlpha > 0.005f)
                    {
                        DrawLayer(canvas, clipRect, _outgoingCommands, _outgoingAlpha, _outgoingOffsetX, colorFilter);
                    }

                    if (_incomingAlpha > 0.005f)
                    {
                        DrawLayer(canvas, clipRect, _commands, _incomingAlpha, _incomingOffsetX, colorFilter);
                    }
                }
                finally
                {
                    colorFilter?.Dispose();
                }
            }
            finally
            {
                canvas.Restore();
            }
        }

        private void DrawLayer(
            SKCanvas canvas,
            SKRect clipRect,
            List<PageDrawCommand> commands,
            float alpha,
            float offsetX,
            SKColorFilter? colorFilter)
        {
            if (commands.Count == 0)
            {
                return;
            }

            float clampedAlpha = Math.Clamp(alpha, 0f, 1f);
            byte alphaByte = (byte)Math.Clamp((int)MathF.Round(clampedAlpha * 255f), 0, 255);
            bool needsAlpha = alphaByte < 255;

            // Isolate ColorFilter matrix offsets inside a SaveLayer when cross-fading so alpha modulates
            // the filtered output identically even when Brightness/Contrast/Sepia/Hue shifts RGB offsets.
            bool useSaveLayer = needsAlpha && colorFilter is not null;

            canvas.Save();
            try
            {
                if (Math.Abs(offsetX) > 0.01f)
                {
                    canvas.Translate(offsetX, 0f);
                }

                using SKPaint? layerPaint = useSaveLayer
                    ? new SKPaint { Color = new SKColor(255, 255, 255, alphaByte) }
                    : null;

                if (useSaveLayer)
                {
                    var layerBounds = new SKRect(
                        clipRect.Left - offsetX,
                        clipRect.Top,
                        clipRect.Right - offsetX,
                        clipRect.Bottom);
                    canvas.SaveLayer(layerBounds, layerPaint);
                }

                SKPaint? placeholderPaint = null;
                using SKPaint? imagePaint = colorFilter is not null || needsAlpha
                    ? new SKPaint
                    {
                        Color = useSaveLayer ? SKColors.White : new SKColor(255, 255, 255, alphaByte),
                        ColorFilter = colorFilter
                    }
                    : null;

                try
                {
                    for (int i = 0; i < commands.Count; i++)
                    {
                        PageDrawCommand command = commands[i];
                        if (command.Lease is null || command.Lease.IsDisposed)
                        {
                            placeholderPaint ??= new SKPaint
                            {
                                Color = needsAlpha
                                    ? _placeholderColor.WithAlpha((byte)((_placeholderColor.Alpha * alphaByte) / 255))
                                    : _placeholderColor,
                                Style = SKPaintStyle.Fill,
                                IsAntialias = true
                            };
                            canvas.DrawRoundRect(command.DestRect, 8f, 8f, placeholderPaint);
                            continue;
                        }

                        canvas.DrawImage(
                            command.Lease.Page.Image,
                            command.SourceRect,
                            command.DestRect,
                            HighQualitySampling,
                            imagePaint);
                    }
                }
                finally
                {
                    placeholderPaint?.Dispose();
                }

                if (useSaveLayer)
                {
                    canvas.Restore();
                }
            }
            finally
            {
                canvas.Restore();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            for (int i = 0; i < _commands.Count; i++)
            {
                _commands[i].Lease?.Dispose();
            }

            _commands.Clear();

            if (_outgoingCommands is not null)
            {
                for (int i = 0; i < _outgoingCommands.Count; i++)
                {
                    _outgoingCommands[i].Lease?.Dispose();
                }

                _outgoingCommands.Clear();
            }
        }
    }
}
