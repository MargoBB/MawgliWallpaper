using System.Numerics;
using System.Drawing;
using System.Drawing.Imaging;
using MawgliWallpaper.Core;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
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
    private readonly Dictionary<string, ID2D1Bitmap> _images = new(StringComparer.OrdinalIgnoreCase);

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
        var drawCalls = 0;
        foreach (var item in scene.Objects.Where(x => x.Enabled))
        {
            var image = item.GetComponent<ImageComponent>();
            if (image is null || !image.Enabled) continue;
            var path = resolveAsset(image.AssetPath);
            if (!File.Exists(path)) continue;
            var bitmap = GetBitmap(path);
            var t = item.Transform;
            var width = Math.Max(1, t.Size.X * t.Scale.X); var height = Math.Max(1, t.Size.Y * t.Scale.Y);
            var center = new System.Numerics.Vector2(t.Position.X + width / 2, t.Position.Y + height / 2);
            context.Transform = Matrix3x2.CreateRotation(t.Rotation * MathF.PI / 180f, center) * sceneTransform;
            context.DrawBitmap(bitmap, new Rect(t.Position.X, t.Position.Y, width, height), Math.Clamp(t.Opacity, 0, 1), Vortice.Direct2D1.BitmapInterpolationMode.Linear, new Rect(0, 0, bitmap.Size.Width, bitmap.Size.Height));
            drawCalls++;
        }
        context.Transform = Matrix3x2.Identity;
        context.EndDraw();
        _swapChain!.Present(options.VSync ? 1u : 0u, PresentFlags.None);
        return new RenderStatistics(_images.Count, drawCalls);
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
        _target?.Dispose(); _context?.Dispose(); _d2dDevice?.Dispose(); _d2dFactory?.Dispose();
        _swapChain?.Dispose();
        if (_device is not null) DirectX11DeviceManager.Release();
        _device = null;
    }
}
