using System.Text.Json;

namespace MawgliWallpaper.Runtime;

public sealed class ApplicationSettings
{
    public bool StartApplicationWithWindows { get; set; } = false;
    public bool ApplyWallpaperAtStartup { get; set; } = false;
    public int Fps { get; set; } = 60;
    public bool VSync { get; set; } = true;
    public Dictionary<string, string> WallpaperAssignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public static string AppFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MawgliWallpaper");
    public static ApplicationSettings Load()
    {
        var path = Path.Combine(AppFolder, "settings.json"); if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<ApplicationSettings>(File.ReadAllText(path), Options) ?? new(); } catch { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(AppFolder); File.WriteAllText(Path.Combine(AppFolder, "settings.json"), JsonSerializer.Serialize(this, Options));
    }
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}
