namespace MawgliWallpaper.Runtime;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(nint value);
    [STAThread]
    private static int Main(string[] args)
    {
        RuntimeOptions options;
        try { options = RuntimeOptions.Parse(args); }
        catch (ArgumentException error) { MessageBox.Show(error.Message, "Mawgli Wallpaper"); return 2; }
        if (options.Mode == RuntimeMode.None) { MessageBox.Show(RuntimeOptions.Usage, "Mawgli Wallpaper"); return 0; }
        if (options.Mode == RuntimeMode.Shutdown) return RuntimeController.RequestShutdown();
        // Per-monitor-v2 affects only this process's coordinate virtualization; it never changes the user's system DPI.
        SetProcessDpiAwarenessContext(new nint(-4));
        ApplicationConfiguration.Initialize();
        using var controller = new RuntimeController(options);
        return controller.Run();
    }
}
