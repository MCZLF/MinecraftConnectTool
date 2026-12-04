using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace MinecraftConnectTool.Controls;

internal sealed class ViewportPhoto : IImage, IDisposable
{
    private readonly PhotoPixels _pixels;
    private readonly DispatcherTimer _resizeTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private Image? _control;
    private bool _disposed;

    private ViewportPhoto(PhotoPixels pixels)
    {
        Size = new Size(pixels.Width, pixels.Height);
        _pixels = pixels;
        _resizeTimer.Tick += OnResizeSettled;
    }

    public Size Size { get; }

    public static ViewportPhoto? TryLoad(string path)
    {
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            return null;

        using var stream = File.OpenRead(path);
        using var data = SKData.Create(stream);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg
            || codec.Info.AlphaType != SKAlphaType.Opaque
            || codec.Info.ColorSpace is { IsSrgb: false }
            || (long)codec.Info.Width * codec.Info.Height < 6_000_000)
            return null;

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null)
            return null;

        bitmap.SetImmutable();
        return new ViewportPhoto(new PhotoPixels(SKImage.FromBitmap(bitmap), SKData.CreateCopy(data.AsSpan())));
    }

    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
    {
        if (!_disposed)
            context.Custom(new PhotoDraw(_pixels, sourceRect, destRect, _resizeTimer.IsEnabled));
    }

    public void OnResize(Image control)
    {
        _control = control;
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void OnResizeSettled(object? sender, EventArgs e)
    {
        _resizeTimer.Stop();
        _control?.InvalidateVisual();
        _control = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _resizeTimer.Stop();
        _control = null;
        _pixels.Release();
    }

    private sealed class PhotoDraw : ICustomDrawOperation
    {
        private readonly object _lifetimeLock = new();
        private PhotoPixels? _pixels;
        private readonly Rect _source;
        private readonly Rect _destination;
        private readonly bool _resizing;

        public PhotoDraw(PhotoPixels pixels, Rect source, Rect destination, bool resizing)
        {
            pixels.AddReference();
            _pixels = pixels;
            _source = source;
            _destination = destination;
            _resizing = resizing;
        }

        public Rect Bounds => _destination;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose()
        {
            lock (_lifetimeLock)
            {
                _pixels?.Release();
                _pixels = null;
            }
        }

        public void Render(ImmediateDrawingContext context)
        {
            lock (_lifetimeLock)
                _pixels?.Draw(context, _source, _destination, _resizing);
        }
    }

    private sealed class PhotoPixels(SKImage initialRaster, SKData encoded)
    {
        private readonly object _renderLock = new();
        private int _references = 1;
        private SKImage? _raster = initialRaster;
        private Bitmap? _fallbackBitmap;
        private SKImage? _viewport;
        private GRContext? _gpuContext;
        private SKMatrix _transform;
        private SKRect _source;
        private SKRect _destination;
        private readonly SKPaint _paint = new() { FilterQuality = SKFilterQuality.Low };

        public int Width { get; } = initialRaster.Width;
        public int Height { get; } = initialRaster.Height;

        public void AddReference() => Interlocked.Increment(ref _references);

        public void Release()
        {
            if (Interlocked.Decrement(ref _references) == 0)
                Dispose();
        }

        private Bitmap FallbackBitmap
        {
            get
            {
                if (_fallbackBitmap is not null)
                    return _fallbackBitmap;
                using var stream = encoded.AsStream();
                return _fallbackBitmap = new Bitmap(stream);
            }
        }

        public void Draw(ImmediateDrawingContext context, Rect source, Rect destination, bool resizing)
        {
            lock (_renderLock)
            {
                if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature)
                {
                    context.DrawBitmap(FallbackBitmap, source, destination);
                    return;
                }

                using var lease = feature.Lease();
                Draw(lease.SkCanvas, lease.GrContext, source, destination, resizing, lease.CurrentOpacity);
            }
        }

        private void Draw(SKCanvas canvas, GRContext? gpu, Rect source, Rect destination, bool resizing, double opacity)
        {
            var src = ToSkRect(source);
            var dst = ToSkRect(destination);
            var matrix = canvas.TotalMatrix;
            var bounds = matrix.MapRect(dst);
            var left = (int)Math.Floor(bounds.Left);
            var top = (int)Math.Floor(bounds.Top);
            var width = (int)Math.Ceiling(bounds.Right) - left;
            var height = (int)Math.Ceiling(bounds.Bottom) - top;
            var canCache = gpu is { IsAbandoned: false } && opacity == 1 && matrix.SkewX == 0 && matrix.SkewY == 0
                && matrix.Persp0 == 0 && matrix.Persp1 == 0 && width > 0 && height > 0
                && (long)Width * Height - (long)width * height >= 1_000_000;

            if (canCache && _viewport is { } viewport && ReferenceEquals(_gpuContext, gpu)
                && _transform.Equals(matrix) && _source == src && _destination == dst)
            {
                DrawViewport(canvas, viewport, left, top);
                return;
            }

            ReleaseViewport();
            var raster = GetRaster();
            if (raster is null)
                return;
            _paint.Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255));

            if (canCache && !resizing)
            {
                using var surface = SKSurface.Create(gpu, false,
                    new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (surface is not null)
                {
                    // Rasterize with the same device-pixel transform as the window.
                    var position = matrix;
                    position.TransX -= left;
                    position.TransY -= top;
                    surface.Canvas.Clear(SKColors.Transparent);
                    surface.Canvas.SetMatrix(position);
                    surface.Canvas.DrawImage(raster, src, dst, _paint);
                    if (surface.Snapshot() is { } image)
                    {
                        _viewport = image;
                        _gpuContext = gpu;
                        _transform = matrix;
                        _source = src;
                        _destination = dst;
                        DrawViewport(canvas, image, left, top);
                        _raster?.Dispose();
                        _raster = null;
                        return;
                    }
                }
            }

            canvas.DrawImage(raster, src, dst, _paint);
        }

        private SKImage? GetRaster()
        {
            if (_raster is not null)
                return _raster;
            using var bitmap = SKBitmap.Decode(encoded);
            if (bitmap is null)
                return null;
            bitmap.SetImmutable();
            return _raster = SKImage.FromBitmap(bitmap);
        }

        private static SKRect ToSkRect(Rect rect) =>
            new((float)rect.X, (float)rect.Y, (float)rect.Right, (float)rect.Bottom);

        private static void DrawViewport(SKCanvas canvas, SKImage viewport, int left, int top)
        {
            canvas.Save();
            try
            {
                canvas.ResetMatrix();
                canvas.DrawImage(viewport, left, top);
            }
            finally
            {
                canvas.Restore();
            }
        }

        private void ReleaseViewport()
        {
            _viewport?.Dispose();
            _viewport = null;
            _gpuContext = null;
        }

        private void Dispose()
        {
            ReleaseViewport();
            _raster?.Dispose();
            _fallbackBitmap?.Dispose();
            _paint.Dispose();
            encoded.Dispose();
        }
    }
}
