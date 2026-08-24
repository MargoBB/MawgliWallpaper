using System.Runtime.InteropServices;

namespace MawgliWallpaper.Runtime.Platform.Windows;

public sealed record MonitorInfo(string Id, string Name, Rectangle Bounds, Rectangle WorkingArea, uint Dpi, bool IsPrimary)
{
    public int Width => Bounds.Width; public int Height => Bounds.Height; public float DpiScale => Dpi / 96f;
}

public sealed class MonitorManager
{
    public IReadOnlyList<MonitorInfo> GetMonitors() => Screen.AllScreens.Select((screen, index) => new MonitorInfo(
        index.ToString(), screen.DeviceName, screen.Bounds, screen.WorkingArea, ReadDpi(screen), screen.Primary)).ToArray();
    public MonitorInfo? Find(string idOrIndex) => GetMonitors().FirstOrDefault(x => x.Id == idOrIndex || x.Name.Equals(idOrIndex, StringComparison.OrdinalIgnoreCase));
    private static uint ReadDpi(Screen screen)
    {
        var point = new NativePoint(screen.Bounds.Left + 1, screen.Bounds.Top + 1); var monitor = MonitorFromPoint(point, 2);
        return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi : 96;
    }
    [StructLayout(LayoutKind.Sequential)] private readonly record struct NativePoint(int X, int Y);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
}
