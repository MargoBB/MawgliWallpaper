using MawgliWallpaper.Graphics;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Runtime;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 0 || !File.Exists(args[0]))
        {
            MessageBox.Show("Usage: MawgliWallpaper.Runtime.exe <project.mwp>", "Mawgli Wallpaper");
            return;
        }

        ApplicationConfiguration.Initialize();
        using var loaded = new ProjectArchive().Load(args[0]);
        using var renderer = new DirectX11Renderer();
        using var window = new RenderWindow(loaded, renderer);
        Application.Run(window);
    }
}
