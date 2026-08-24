using System.Diagnostics;
using MawgliWallpaper.Core;
using MawgliWallpaper.Graphics;
using MawgliWallpaper.ProjectSystem;
using MawgliWallpaper.Runtime.Platform.Windows;

namespace MawgliWallpaper.Runtime;

internal sealed class WallpaperSession : IDisposable
{
    private readonly LoadedProject _project; private readonly IRenderer _renderer = new DirectX11Renderer(); private readonly ApplicationSettings _settings;
    private readonly SceneScalingMode _scaling; private readonly bool _debug; private readonly System.Windows.Forms.Timer _timer; private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _frames; private long _sampleStart; private double _fps; private RenderStatistics _statistics = new(0, 0);
    public WallpaperWindow Window { get; }
    public WallpaperSession(LoadedProject project, MonitorInfo monitor, ApplicationSettings settings, SceneScalingMode scaling, bool debug)
    {
        _project = project; _settings = settings; _scaling = scaling; _debug = debug; Window = new(monitor);
        _timer = new System.Windows.Forms.Timer { Interval = Math.Max(1, 1000 / Math.Clamp(settings.Fps, 1, 240)) }; _timer.Tick += Render;
    }
    public void Start()
    {
        Window.Show(); _renderer.Initialize(Window.Handle, Window.ClientSize.Width, Window.ClientSize.Height); _sampleStart = _clock.ElapsedTicks; _timer.Start();
    }
    private void Render(object? sender, EventArgs e)
    {
        _statistics = _renderer.Render(_project.Project.Scene, _project.ResolveAsset,
            new(_project.Project.Resolution.Width, _project.Project.Resolution.Height, Window.ClientSize.Width, Window.ClientSize.Height, _settings.VSync, _scaling));
        _frames++; var now = _clock.ElapsedTicks;
        if ((now - _sampleStart) / (double)Stopwatch.Frequency >= 1) { _fps = _frames * Stopwatch.Frequency / (double)(now - _sampleStart); _frames = 0; _sampleStart = now; }
        if (_debug) DrawDebug();
    }
    private void DrawDebug()
    {
        var monitor = Window.Monitor; var parent = WindowsInterop.GetParent(Window.Handle); var text = $"Mawgli Runtime\nMode: Wallpaper\nMonitor: {monitor.Id} ({monitor.Name})\nResolution: {monitor.Width}x{monitor.Height}\nDPI: {monitor.DpiScale:P0}\nWallpaper HWND: 0x{Window.Handle:X}\nParent HWND: 0x{parent:X}\nRenderer: D3D11\nFPS: {_fps:F1}\nTextures: {_statistics.TextureCount}\nDraw calls: {_statistics.DrawCalls}";
        using var graphics = Window.CreateGraphics(); var bounds = new Rectangle(12, 12, 360, 220); using var brush = new SolidBrush(Color.FromArgb(215, 8, 10, 16)); graphics.FillRectangle(brush, bounds);
        TextRenderer.DrawText(graphics, text, Window.Font, bounds, Color.White, TextFormatFlags.Left | TextFormatFlags.Top);
    }
    public void Dispose() { _timer.Stop(); _timer.Dispose(); _renderer.Dispose(); Window.Dispose(); }
}
