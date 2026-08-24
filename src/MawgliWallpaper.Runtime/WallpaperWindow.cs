using MawgliWallpaper.Runtime.Platform.Windows;

namespace MawgliWallpaper.Runtime;

internal sealed class WallpaperWindow : Form
{
    public MonitorInfo Monitor { get; private set; }
    public event EventHandler? DisplayConfigurationChanged;
    public WallpaperWindow(MonitorInfo monitor)
    {
        Monitor = monitor; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Bounds = monitor.Bounds;
    }
    protected override bool ShowWithoutActivation => true;
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg is 0x007E or 0x02E0) DisplayConfigurationChanged?.Invoke(this, EventArgs.Empty); // WM_DISPLAYCHANGE / WM_DPICHANGED
    }
}
