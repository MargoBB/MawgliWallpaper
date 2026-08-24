namespace MawgliWallpaper.Runtime.Platform.Windows;

internal sealed class DesktopWallpaperHost : IDesktopWallpaperHost
{
    public nint HostHandle { get; private set; }
    public string HostKind { get; private set; } = "Unknown";
    public void Initialize()
    {
        var progman = WindowsInterop.FindWindow("Progman", null);
        if (progman == 0) throw WindowsInterop.Win32Failure("FindWindow(Progman)");
        WindowsInterop.SetLastError(0);
        var sent = WindowsInterop.SendMessageTimeout(progman, 0x052C, 0xD, 0x1, 0, 2000, out _);
        if (sent == 0 && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 0) throw WindowsInterop.Win32Failure("WorkerW request");
        nint worker = 0;
        WindowsInterop.EnumWindows((top, _) =>
        {
            if (WindowsInterop.FindWindowEx(top, 0, "SHELLDLL_DefView", null) == 0) return true;
            worker = WindowsInterop.FindWindowEx(0, top, "WorkerW", null);
            if (worker == 0) worker = WindowsInterop.FindWindowEx(top, 0, "WorkerW", null);
            return worker == 0;
        }, 0);
        HostHandle = worker != 0 ? worker : progman; HostKind = worker != 0 ? "WorkerW" : "Progman";
    }
    public void AttachOwnedWindow(WallpaperWindow window, MonitorInfo monitor)
    {
        EnsureReady(); WindowsInterop.EnsureOwnedWindow(window.Handle);
        WindowsInterop.SetLastError(0); var previous = WindowsInterop.SetParent(window.Handle, HostHandle);
        if (previous == 0 && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 0) throw WindowsInterop.Win32Failure("SetParent(owned wallpaper window)");
        var style = WindowsInterop.GetWindowLongPtr(window.Handle, WindowsInterop.GwlStyle).ToInt64();
        WindowsInterop.SetLastError(0); var oldStyle = WindowsInterop.SetWindowLongPtr(window.Handle, WindowsInterop.GwlStyle, new nint((style | WindowsInterop.WsChild) & ~WindowsInterop.WsPopup));
        if (oldStyle == 0 && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 0) throw WindowsInterop.Win32Failure("SetWindowLongPtr(owned wallpaper window)");
        ResizeOwnedWindow(window, monitor);
    }
    public void ResizeOwnedWindow(WallpaperWindow window, MonitorInfo monitor)
    {
        EnsureReady(); WindowsInterop.EnsureOwnedWindow(window.Handle);
        if (!WindowsInterop.GetWindowRect(HostHandle, out var host)) throw WindowsInterop.Win32Failure("GetWindowRect(desktop host)");
        if (!WindowsInterop.SetWindowPos(window.Handle, 1, monitor.Bounds.X - host.Left, monitor.Bounds.Y - host.Top, monitor.Width, monitor.Height, 0x0010 | 0x0040))
            throw WindowsInterop.Win32Failure("SetWindowPos(owned wallpaper window)");
    }
    public void DestroyOwnedWindow(WallpaperWindow window)
    {
        if (window.IsDisposed) return; WindowsInterop.EnsureOwnedWindow(window.Handle); window.Close();
    }
    public void Dispose() { HostHandle = 0; }
    private void EnsureReady() { if (HostHandle == 0) throw new InvalidOperationException("Desktop wallpaper host is not initialized."); }
}
