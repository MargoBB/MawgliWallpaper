using MawgliWallpaper.Graphics;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Runtime;

internal sealed class RenderWindow : Form
{
    private readonly LoadedProject _loaded;
    private readonly IRenderer _renderer;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };

    public RenderWindow(LoadedProject loaded, IRenderer renderer)
    {
        _loaded = loaded;
        _renderer = renderer;
        Text = "Mawgli Wallpaper Runtime — Stage 1";
        ClientSize = new Size(960, 540);
        StartPosition = FormStartPosition.CenterScreen;
        Load += (_, _) => { _renderer.Initialize(Handle, ClientSize.Width, ClientSize.Height); _timer.Start(); };
        Resize += (_, _) => _renderer.Resize(ClientSize.Width, ClientSize.Height);
        _timer.Tick += (_, _) => _renderer.Render(_loaded.Project.Scene, _loaded.ResolveAsset,
            new(_loaded.Project.Resolution.Width, _loaded.Project.Resolution.Height, ClientSize.Width, ClientSize.Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
