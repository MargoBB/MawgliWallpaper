namespace MawgliWallpaper.Runtime.Platform.Windows;
internal interface IDesktopWallpaperHost : IDisposable
{
    nint HostHandle { get; }
    string HostKind { get; }
    void Initialize();
    void AttachOwnedWindow(WallpaperWindow window, MonitorInfo monitor);
    void ResizeOwnedWindow(WallpaperWindow window, MonitorInfo monitor);
    void DestroyOwnedWindow(WallpaperWindow window);
}
