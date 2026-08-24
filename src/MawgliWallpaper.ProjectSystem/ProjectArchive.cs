using System.IO.Compression;
using System.Text.Json;
using MawgliWallpaper.Core;

namespace MawgliWallpaper.ProjectSystem;

public sealed record LoadedProject(WallpaperProject Project, string WorkingDirectory) : IDisposable
{
    public string ResolveAsset(string relativePath)
    {
        var root = Path.GetFullPath(WorkingDirectory) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(WorkingDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Asset path escapes the project archive.");
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(WorkingDirectory)) Directory.Delete(WorkingDirectory, true);
    }
}

public sealed class ProjectArchive
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public WallpaperProject CreateProject(string name, int width = 1920, int height = 1080) => new()
    {
        Name = name,
        Resolution = new Resolution { Width = width, Height = height }
    };

    public string ImportAsset(WallpaperProject project, string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Image was not found.", sourcePath);
        var existing = PendingAssets.FirstOrDefault(x => ReferenceEquals(x.Key.Item1, project) && Path.GetFullPath(x.Value).Equals(Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(existing.Key.Item2)) return existing.Key.Item2;
        var safeName = Path.GetFileName(sourcePath);
        var assetPath = $"assets/{Guid.NewGuid():N}_{safeName}";
        PendingAssets[(project, assetPath)] = sourcePath;
        return assetPath;
    }

    public void AddImage(WallpaperProject project, string sourcePath)
    {
        var assetPath = ImportAsset(project, sourcePath);
        var item = new GameObject { Name = Path.GetFileNameWithoutExtension(sourcePath) };
        item.Components.Add(new ImageComponent { AssetPath = assetPath });
        project.Scene.Objects.Add(item);
    }

    private readonly Dictionary<(WallpaperProject, string), string> PendingAssets = new();

    public bool TryResolveAsset(WallpaperProject project, string assetPath, out string path)
    {
        if (PendingAssets.TryGetValue((project, assetPath), out var source) && File.Exists(source)) { path = source; return true; }
        path = string.Empty; return false;
    }

    public void Save(WallpaperProject project, string destination)
    {
        if (project.Version != WallpaperProject.CurrentVersion)
            throw new InvalidDataException($"Unsupported project version: {project.Version}.");

        var fullPath = Path.GetFullPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporary = fullPath + ".tmp";
        if (File.Exists(temporary)) File.Delete(temporary);
        using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            var manifest = archive.CreateEntry("project.json", CompressionLevel.Optimal);
            using (var stream = manifest.Open()) JsonSerializer.Serialize(stream, project, JsonOptions);
            foreach (var image in project.Scene.Objects.SelectMany(o => o.Components).OfType<ImageComponent>().DistinctBy(x => x.AssetPath, StringComparer.OrdinalIgnoreCase))
            {
                if (!PendingAssets.TryGetValue((project, image.AssetPath), out var source)) continue;
                archive.CreateEntryFromFile(source, image.AssetPath, CompressionLevel.Optimal);
            }
        }
        File.Move(temporary, fullPath, true);
    }

    public LoadedProject Load(string source)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("Project was not found.", source);
        var working = Path.Combine(Path.GetTempPath(), "MawgliWallpaper", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(working);
        try
        {
            ZipFile.ExtractToDirectory(source, working);
            var manifest = Path.Combine(working, "project.json");
            var project = JsonSerializer.Deserialize<WallpaperProject>(File.ReadAllText(manifest), JsonOptions)
                ?? throw new InvalidDataException("Project manifest is empty.");
            if (project.Version is < 1 or > WallpaperProject.CurrentVersion)
                throw new InvalidDataException($"Unsupported project version: {project.Version}.");
            if (project.Version == 1)
            {
                foreach (var item in project.Scene.Objects)
                    item.Transform.Size = new(project.Resolution.Width, project.Resolution.Height);
                project.Version = WallpaperProject.CurrentVersion;
            }
            foreach (var image in project.Scene.Objects.SelectMany(o => o.Components).OfType<ImageComponent>())
            {
                var extracted = Path.Combine(working, image.AssetPath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(extracted)) PendingAssets[(project, image.AssetPath)] = extracted;
            }
            return new LoadedProject(project, working);
        }
        catch
        {
            Directory.Delete(working, true);
            throw;
        }
    }
}
