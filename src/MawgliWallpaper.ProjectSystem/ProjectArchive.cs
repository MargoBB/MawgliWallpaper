using System.Drawing;
using System.IO.Compression;
using System.Text.Json;
using MawgliWallpaper.Core;

namespace MawgliWallpaper.ProjectSystem;

public enum AssetConflictAction { Replace, KeepBoth, Cancel }

public sealed record LoadedProject(WallpaperProject Project, string WorkingDirectory) : IDisposable
{
    public string ResolveAsset(string reference)
    {
        var relativePath = Guid.TryParse(reference, out var id) ? Project.Assets.FirstOrDefault(x => x.Id == id)?.RelativePath ?? $".missing/{id:N}" : reference;
        var root = Path.GetFullPath(WorkingDirectory) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(WorkingDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Asset path escapes the project archive.");
        return path;
    }
    public void Dispose() { if (Directory.Exists(WorkingDirectory)) Directory.Delete(WorkingDirectory, true); }
}

public sealed class AssetCache<T>
{
    private readonly Dictionary<Guid, T> _items = [];
    public int DiskLoads { get; private set; }
    public int CacheHits { get; private set; }
    public T Get(Guid id, Func<T> loader) { if (_items.TryGetValue(id, out var value)) { CacheHits++; return value; } value = loader(); _items[id] = value; DiskLoads++; return value; }
    public void Remove(Guid id) => _items.Remove(id);
    public void Clear() => _items.Clear();
}

public sealed class AssetManager(ProjectArchive archive)
{
    public Asset? ImportImage(WallpaperProject project, string path, AssetConflictAction action = AssetConflictAction.KeepBoth) => archive.ImportImage(project, path, action);
    public bool Delete(WallpaperProject project, Guid id) => archive.DeleteAsset(project, id);
    public int UsageCount(WallpaperProject project, Guid id) => project.Scene.Objects.Count(x => x.GetComponent<ImageComponent>()?.AssetId == id);
    public bool Rename(WallpaperProject project, Guid id, string name) => archive.RenameAsset(project, id, name);
    public bool TryResolve(WallpaperProject project, Guid id, out string path) => archive.TryResolveAsset(project, id, out path);
}

public sealed class ProjectArchive
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Dictionary<(WallpaperProject Project, Guid AssetId), string> _assetFiles = [];
    public WallpaperProject CreateProject(string name, int width = 1920, int height = 1080) => new() { Name = name, Resolution = new Resolution { Width = width, Height = height } };

    public Asset? ImportImage(WallpaperProject project, string sourcePath, AssetConflictAction action = AssetConflictAction.KeepBoth)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Image was not found.", sourcePath);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant(); if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp")) throw new InvalidDataException("Only PNG, JPG/JPEG and BMP images are supported.");
        var fileName = Path.GetFileName(sourcePath); var conflict = project.Assets.FirstOrDefault(x => x.Type == AssetType.Image && Path.GetFileName(x.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (conflict is not null && action == AssetConflictAction.Cancel) return null; var metadata = ReadMetadata(sourcePath);
        if (conflict is not null && action == AssetConflictAction.Replace) { conflict.Name = Path.GetFileNameWithoutExtension(fileName); conflict.FileSize = new FileInfo(sourcePath).Length; conflict.Image = metadata; _assetFiles[(project, conflict.Id)] = sourcePath; return conflict; }
        if (conflict is not null) fileName = UniqueFileName(project, fileName);
        var asset = new Asset { Name = Path.GetFileNameWithoutExtension(fileName), Type = AssetType.Image, RelativePath = $"Assets/Images/{fileName}", FileSize = new FileInfo(sourcePath).Length, Image = metadata };
        project.Assets.Add(asset); _assetFiles[(project, asset.Id)] = sourcePath; return asset;
    }

    public string ImportAsset(WallpaperProject project, string sourcePath) => ImportImage(project, sourcePath)!.RelativePath;
    public void AddImage(WallpaperProject project, string sourcePath) { var asset = ImportImage(project, sourcePath)!; var item = new GameObject { Name = asset.Name }; item.Components.Add(new ImageComponent { AssetId = asset.Id }); project.Scene.Objects.Add(item); }
    public bool TryResolveAsset(WallpaperProject project, Guid assetId, out string path) { if (_assetFiles.TryGetValue((project, assetId), out var source) && File.Exists(source)) { path = source; return true; } path = string.Empty; return false; }
    public bool TryResolveAsset(WallpaperProject project, string reference, out string path) { if (Guid.TryParse(reference, out var id)) return TryResolveAsset(project, id, out path); var asset = project.Assets.FirstOrDefault(x => x.RelativePath.Equals(reference, StringComparison.OrdinalIgnoreCase)); if (asset is not null) return TryResolveAsset(project, asset.Id, out path); path = string.Empty; return false; }
    public bool DeleteAsset(WallpaperProject project, Guid id) { var asset = project.Assets.FirstOrDefault(x => x.Id == id); if (asset is null) return false; project.Assets.Remove(asset); _assetFiles.Remove((project, id)); return true; }
    public bool RenameAsset(WallpaperProject project, Guid id, string name) { var asset = project.Assets.FirstOrDefault(x => x.Id == id); if (asset is null || string.IsNullOrWhiteSpace(name)) return false; var extension = Path.GetExtension(asset.RelativePath); var fileName = Path.GetFileNameWithoutExtension(name.Trim()) + extension; if (project.Assets.Any(x => x.Id != id && Path.GetFileName(x.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase))) fileName = UniqueFileName(project, fileName); asset.Name = Path.GetFileNameWithoutExtension(fileName); asset.RelativePath = $"Assets/Images/{fileName}"; return true; }

    public void Save(WallpaperProject project, string destination)
    {
        if (project.Version != WallpaperProject.CurrentVersion) throw new InvalidDataException($"Unsupported project version: {project.Version}."); var fullPath = Path.GetFullPath(destination); Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!); var temporary = fullPath + ".tmp"; if (File.Exists(temporary)) File.Delete(temporary);
        using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create)) { var manifest = archive.CreateEntry("project.json", CompressionLevel.Optimal); using (var stream = manifest.Open()) JsonSerializer.Serialize(stream, project, JsonOptions); foreach (var asset in project.Assets) if (_assetFiles.TryGetValue((project, asset.Id), out var source) && File.Exists(source)) archive.CreateEntryFromFile(source, asset.RelativePath, CompressionLevel.Optimal); }
        File.Move(temporary, fullPath, true);
    }

    public LoadedProject Load(string source)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("Project was not found.", source); var working = Path.Combine(Path.GetTempPath(), "MawgliWallpaper", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(working);
        try { ZipFile.ExtractToDirectory(source, working); var manifest = Path.Combine(working, "project.json"); var project = JsonSerializer.Deserialize<WallpaperProject>(File.ReadAllText(manifest), JsonOptions) ?? throw new InvalidDataException("Project manifest is empty."); if (project.Version is < 1 or > WallpaperProject.CurrentVersion) throw new InvalidDataException($"Unsupported project version: {project.Version}."); if (project.Version == 1) foreach (var item in project.Scene.Objects) item.Transform.Size = new(project.Resolution.Width, project.Resolution.Height); if (project.Version < 3) MigrateLegacyAssets(project, working); project.Version = WallpaperProject.CurrentVersion; foreach (var asset in project.Assets) { var extracted = SafeAssetPath(working, asset.RelativePath); if (File.Exists(extracted)) _assetFiles[(project, asset.Id)] = extracted; } return new LoadedProject(project, working); }
        catch { Directory.Delete(working, true); throw; }
    }

    private static void MigrateLegacyAssets(WallpaperProject project, string working)
    {
        foreach (var image in project.Scene.Objects.SelectMany(x => x.Components).OfType<ImageComponent>().Where(x => x.AssetId == Guid.Empty && !string.IsNullOrWhiteSpace(x.AssetPath))) { var asset = project.Assets.FirstOrDefault(x => x.RelativePath.Equals(image.AssetPath, StringComparison.OrdinalIgnoreCase)); if (asset is null) { var path = SafeAssetPath(working, image.AssetPath); asset = new Asset { Name = Path.GetFileNameWithoutExtension(image.AssetPath), Type = AssetType.Image, RelativePath = image.AssetPath, FileSize = File.Exists(path) ? new FileInfo(path).Length : 0, Image = File.Exists(path) ? ReadMetadata(path) : null }; project.Assets.Add(asset); } image.AssetId = asset.Id; image.AssetPath = string.Empty; }
    }
    private static string SafeAssetPath(string rootDirectory, string relativePath) { var root = Path.GetFullPath(rootDirectory) + Path.DirectorySeparatorChar; var path = Path.GetFullPath(Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar))); if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Asset path escapes the project archive."); return path; }
    private static ImageMetadata ReadMetadata(string path) { var format = Path.GetExtension(path).TrimStart('.').ToUpperInvariant(); try { using var image = Image.FromFile(path); return new() { Width = image.Width, Height = image.Height, Format = format, HasAlpha = Image.IsAlphaPixelFormat(image.PixelFormat) || Image.IsExtendedPixelFormat(image.PixelFormat) }; } catch (OutOfMemoryException) { return new() { Format = format }; } catch (ArgumentException) { return new() { Format = format }; } }
    private static string UniqueFileName(WallpaperProject project, string fileName) { var stem = Path.GetFileNameWithoutExtension(fileName); var extension = Path.GetExtension(fileName); var index = 1; string candidate; do candidate = $"{stem}_{index++}{extension}"; while (project.Assets.Any(x => Path.GetFileName(x.RelativePath).Equals(candidate, StringComparison.OrdinalIgnoreCase))); return candidate; }
}
