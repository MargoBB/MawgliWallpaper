using System.Numerics;
using System.Drawing;
using System.Drawing.Imaging;
using MawgliWallpaper.Core;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using static Vortice.Direct2D1.D2D1;
using static Vortice.DXGI.DXGI;

namespace MawgliWallpaper.Graphics;

public sealed class DirectX11Renderer : IRenderer
{
    private ID3D11Device? _device;
    private IDXGISwapChain1? _swapChain;
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _context;
    private ID2D1Bitmap1? _target;
    private IDWriteFactory? _writeFactory;
    private readonly Dictionary<string, ID2D1Bitmap> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly ITimeProvider _timeProvider = new SystemTimeProvider();

    public void Initialize(nint windowHandle, int width, int height)
    {
        _device = DirectX11DeviceManager.Acquire();

        using var dxgiDevice = _device!.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        var description = new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, width), Height = (uint)Math.Max(1, height),
            Format = Format.B8G8R8A8_UNorm, BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Ignore
        };
        _swapChain = factory.CreateSwapChainForHwnd(_device, windowHandle, description);
        _d2dFactory = D2D1CreateFactory<ID2D1Factory1>();
        _writeFactory = Vortice.DirectWrite.DWrite.DWriteCreateFactory<IDWriteFactory>();
        _d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
        _context = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        CreateTarget();
    }

    private void CreateTarget()
    {
        using var surface = _swapChain!.GetBuffer<IDXGISurface>(0);
        _target = _context!.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1
        {
            PixelFormat = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            DpiX = 96, DpiY = 96, BitmapOptions = BitmapOptions.Target | BitmapOptions.CannotDraw
        });
        _context.Target = _target;
    }

    public RenderStatistics Render(Scene scene, Func<string, string> resolveAsset, RenderOptions options)
    {
        var context = _context ?? throw new InvalidOperationException("Renderer is not initialized.");
        context.BeginDraw();
        context.Clear(new Color4(0.025f, 0.03f, 0.05f, 1));
        var sx = options.TargetWidth / (float)Math.Max(1, options.ProjectWidth);
        var sy = options.TargetHeight / (float)Math.Max(1, options.ProjectHeight);
        var scale = options.Scaling == SceneScalingMode.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var offset = new System.Numerics.Vector2((options.TargetWidth - options.ProjectWidth * scale) / 2f, (options.TargetHeight - options.ProjectHeight * scale) / 2f);
        var sceneTransform = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(offset);
        var now = _timeProvider.LocalNow;
        var drawCalls = 0;
        foreach (var item in scene.Objects.Where(x => x.Enabled))
        {
            var image = item.GetComponent<ImageComponent>();
            var t = item.Transform;
            var width = Math.Max(1, t.Size.X * t.Scale.X); var height = Math.Max(1, t.Size.Y * t.Scale.Y);
            var center = new System.Numerics.Vector2(t.Position.X + width / 2, t.Position.Y + height / 2);
            context.Transform = Matrix3x2.CreateRotation(t.Rotation * MathF.PI / 180f, center) * sceneTransform;
            if (image is { Enabled: true })
            {
                var path = resolveAsset(image.AssetPath);
                if (File.Exists(path))
                {
                    var bitmap = GetBitmap(path);
                    context.DrawBitmap(bitmap, new Rect(t.Position.X, t.Position.Y, width, height), Math.Clamp(t.Opacity, 0, 1), Vortice.Direct2D1.BitmapInterpolationMode.Linear, new Rect(0, 0, bitmap.Size.Width, bitmap.Size.Height));
                    drawCalls++;
                }
            }
            else if (TryGetWidget(item, now, out var text, out var font, out var fontSize, out var color, out var alignment))
            {
                DrawText(context, text, font, fontSize * Math.Max(0.01f, Math.Abs(t.Scale.Y)), color, alignment, t, width, height);
                drawCalls++;
            }
        }
        context.Transform = Matrix3x2.Identity;
        context.EndDraw();
        _swapChain!.Present(options.VSync ? 1u : 0u, PresentFlags.None);
        return new RenderStatistics(_images.Count, drawCalls);
    }

    private void DrawText(ID2D1DeviceContext context, string text, string font, float fontSize, RgbaColor color, MawgliWallpaper.Core.TextAlignment alignment, Transform transform, float width, float height)
    {
        IDWriteTextFormat format;
        try { format = _writeFactory!.CreateTextFormat(font, null, FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, Math.Max(1, fontSize), ""); }
        catch { format = _writeFactory!.CreateTextFormat("Segoe UI", null, FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, Math.Max(1, fontSize), ""); }
        using (format)
        using (var brush = context.CreateSolidColorBrush(new Color4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f * Math.Clamp(transform.Opacity, 0, 1))))
        {
            format.TextAlignment = alignment switch { MawgliWallpaper.Core.TextAlignment.Left => Vortice.DirectWrite.TextAlignment.Leading, MawgliWallpaper.Core.TextAlignment.Right => Vortice.DirectWrite.TextAlignment.Trailing, _ => Vortice.DirectWrite.TextAlignment.Center };
            format.ParagraphAlignment = ParagraphAlignment.Center;
            format.WordWrapping = WordWrapping.Wrap;
            context.DrawText(text, format, new Rect(transform.Position.X, transform.Position.Y, width, height), brush);
        }
    }

    private static bool TryGetWidget(GameObject item, DateTime now, out string text, out string font, out float size, out RgbaColor color, out MawgliWallpaper.Core.TextAlignment alignment)
    {
        if (item.GetComponent<TextComponent>() is { Enabled: true } value) { text = value.Content; font = value.FontFamily; size = value.FontSize; color = value.Color; alignment = value.Alignment; return true; }
        if (item.GetComponent<ClockComponent>() is { Enabled: true } clock) { text = WidgetFormatter.Clock(clock, now); font = clock.FontFamily; size = clock.FontSize; color = clock.Color; alignment = clock.Alignment; return true; }
        if (item.GetComponent<DateComponent>() is { Enabled: true } date) { text = WidgetFormatter.Date(date, now); font = date.FontFamily; size = date.FontSize; color = date.Color; alignment = date.Alignment; return true; }
        text = font = string.Empty; size = 0; color = RgbaColor.White; alignment = MawgliWallpaper.Core.TextAlignment.Center; return false;
    }

    private ID2D1Bitmap GetBitmap(string path)
    {
        if (_images.TryGetValue(path, out var cached)) return cached;
        using var source = new Bitmap(path);
        using var converted = new Bitmap(source.Width, source.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var graphics = System.Drawing.Graphics.FromImage(converted)) graphics.DrawImageUnscaled(source, 0, 0);
        var area = new Rectangle(0, 0, converted.Width, converted.Height);
        var data = converted.LockBits(area, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        ID2D1Bitmap bitmap;
        try
        {
            bitmap = _context!.CreateBitmap(new SizeI(converted.Width, converted.Height), data.Scan0, (uint)data.Stride,
                new BitmapProperties(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)));
        }
        finally { converted.UnlockBits(data); }
        _images[path] = bitmap;
        return bitmap;
    }

    public void Resize(int width, int height)
    {
        if (_swapChain is null || width <= 0 || height <= 0) return;
        _context!.Target = null;
        _target?.Dispose();
        _swapChain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        CreateTarget();
    }

    public void Dispose()
    {
        foreach (var image in _images.Values) image.Dispose();
        _target?.Dispose(); _context?.Dispose(); _d2dDevice?.Dispose(); _d2dFactory?.Dispose(); _writeFactory?.Dispose();
        _swapChain?.Dispose();
        if (_device is not null) DirectX11DeviceManager.Release();
        _device = null;
    }
}
