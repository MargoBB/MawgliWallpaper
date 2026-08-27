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
    private sealed class Entry(T value) { public T Value { get; }=value; public int References { get; set; } }
    private readonly Dictionary<Guid, Entry> _items = [];
    public int DiskLoads { get; private set; }
    public int CacheHits { get; private set; }
    public int Count => _items.Count;
    public T Get(Guid id, Func<T> loader) { if (_items.TryGetValue(id, out var entry)) { CacheHits++; return entry.Value; } var value = loader(); _items[id] = new(value); DiskLoads++; return value; }
    public T Acquire(Guid id,Func<T> loader) { var value=Get(id,loader); _items[id].References++; return value; }
    public bool Release(Guid id) { if (!_items.TryGetValue(id,out var entry) || entry.References==0) return false; entry.References--; return true; }
    public int ReferenceCount(Guid id) => _items.TryGetValue(id,out var entry) ? entry.References : 0;
    public int UnloadUnused() { var ids=_items.Where(pair=>pair.Value.References==0).Select(pair=>pair.Key).ToList(); foreach (var id in ids) _items.Remove(id); return ids.Count; }
    public void Remove(Guid id) => _items.Remove(id);
    public void Clear() { _items.Clear(); DiskLoads=0; CacheHits=0; }
}

public sealed class AssetManager(ProjectArchive archive)
{
    public Asset? ImportImage(WallpaperProject project, string path, AssetConflictAction action = AssetConflictAction.KeepBoth, string folderPath = "Assets/Images") => archive.ImportImage(project, path, action, folderPath);
    public bool Delete(WallpaperProject project, Guid id) => archive.DeleteAsset(project, id);
    public bool Replace(WallpaperProject project,Guid id,string path) => archive.ReplaceAsset(project,id,path);
    public bool Restore(WallpaperProject project,Asset asset,string? sourcePath) => archive.RestoreAsset(project,asset,sourcePath);
    public int UsageCount(WallpaperProject project, Guid id) => project.Scene.Objects.Count(x => x.GetComponent<ImageComponent>()?.AssetId == id);
    public bool Rename(WallpaperProject project, Guid id, string name) => archive.RenameAsset(project, id, name);
    public bool TryResolve(WallpaperProject project, Guid id, out string path) => archive.TryResolveAsset(project, id, out path);
    public AssetFolder CreateFolder(WallpaperProject project, string parentPath, string name) => archive.CreateFolder(project, parentPath, name);
    public bool RenameFolder(WallpaperProject project, Guid id, string name) => archive.RenameFolder(project, id, name);
    public bool MoveAsset(WallpaperProject project, Guid id, string folderPath) => archive.MoveAsset(project, id, folderPath);
    public bool MoveFolder(WallpaperProject project, Guid id, string folderPath) => archive.MoveFolder(project, id, folderPath);
    public bool DeleteFolder(WallpaperProject project, Guid id) => archive.DeleteFolder(project, id);
    public bool SetFolderColor(WallpaperProject project, Guid id, AssetFolderColor color) => archive.SetFolderColor(project, id, color);
    public IReadOnlyList<Asset> Search(WallpaperProject project, string query) => project.Assets.Where(x => x.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
}

public sealed class AssetHistoryService(SceneEditor history, AssetManager assets, WallpaperProject project)
{
    public Asset? ImportImage(string sourcePath, AssetConflictAction action = AssetConflictAction.KeepBoth, string folderPath = "Assets/Images")
    {
        var fileName = Path.GetFileName(sourcePath);
        var conflict = project.Assets.FirstOrDefault(asset => Parent(asset.RelativePath).Equals(Normalize(folderPath), StringComparison.OrdinalIgnoreCase) && Path.GetFileName(asset.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (conflict is not null && action == AssetConflictAction.Cancel) return null;
        if (conflict is not null && action == AssetConflictAction.Replace)
        {
            var before = ProjectArchive.CloneAsset(conflict); assets.TryResolve(project, conflict.Id, out var previousSource);
            history.ExecuteExternalChange(() => assets.Replace(project, conflict.Id, sourcePath), () => Restore(before, previousSource));
            return project.Assets.Single(asset => asset.Id == conflict.Id);
        }
        var imported = assets.ImportImage(project, sourcePath, AssetConflictAction.KeepBoth, folderPath); if (imported is null) return null;
        var snapshot = ProjectArchive.CloneAsset(imported); assets.Delete(project, imported.Id);
        history.ExecuteExternalChange(() => assets.Restore(project, snapshot, sourcePath), () => assets.Delete(project, snapshot.Id));
        return project.Assets.Single(asset => asset.Id == snapshot.Id);
    }
    public bool Delete(Guid id)
    {
        var asset = project.Assets.FirstOrDefault(candidate => candidate.Id == id); if (asset is null) return false;
        var snapshot = ProjectArchive.CloneAsset(asset); assets.TryResolve(project, id, out var source);
        return history.ExecuteExternalChange(() => assets.Delete(project, id), () => assets.Restore(project, snapshot, source));
    }
    public bool Replace(Guid id, string sourcePath)
    {
        var asset = project.Assets.FirstOrDefault(candidate => candidate.Id == id); if (asset is null || !File.Exists(sourcePath)) return false;
        var before = ProjectArchive.CloneAsset(asset); assets.TryResolve(project, id, out var source);
        return history.ExecuteExternalChange(() => assets.Replace(project, id, sourcePath), () => Restore(before, source));
    }
    private void Restore(Asset snapshot, string? source) { assets.Delete(project, snapshot.Id); assets.Restore(project, snapshot, source); }
    private static string Parent(string path) { var normalized=path.Replace('\\','/').Trim('/'); var index=normalized.LastIndexOf('/'); return index<0 ? "Assets" : normalized[..index]; }
    private static string Normalize(string path) { path=path.Replace('\\','/').Trim('/'); return path.Length==0 ? "Assets" : path; }
}

public sealed class ProjectArchive
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Dictionary<(WallpaperProject Project, Guid AssetId), string> _assetFiles = [];
    public WallpaperProject CreateProject(string name, int width = 1920, int height = 1080) => new() { Name = name, Resolution = new Resolution { Width = width, Height = height }, AssetFolders = [new AssetFolder { Name = "Images", RelativePath = "Assets/Images" }] };

    public Asset? ImportImage(WallpaperProject project, string sourcePath, AssetConflictAction action = AssetConflictAction.KeepBoth, string folderPath = "Assets/Images")
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Image was not found.", sourcePath);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant(); if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp")) throw new InvalidDataException("Only PNG, JPG/JPEG and BMP images are supported.");
        folderPath = NormalizeFolder(folderPath); var fileName = Path.GetFileName(sourcePath); var conflict = project.Assets.FirstOrDefault(x => ParentPath(x.RelativePath).Equals(folderPath, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(x.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (conflict is not null && action == AssetConflictAction.Cancel) return null; var metadata = ReadMetadata(sourcePath);
        if (conflict is not null && action == AssetConflictAction.Replace) { conflict.Name = Path.GetFileNameWithoutExtension(fileName); conflict.Extension=extension; conflict.FileSize = new FileInfo(sourcePath).Length; conflict.ImportStatus=AssetImportStatus.Imported; conflict.Image = metadata; _assetFiles[(project, conflict.Id)] = sourcePath; return conflict; }
        if (conflict is not null) fileName = UniqueFileName(project, folderPath, fileName);
        var asset = new Asset { Name = Path.GetFileNameWithoutExtension(fileName), Type = AssetType.Image, RelativePath = $"{folderPath}/{fileName}", FileSize = new FileInfo(sourcePath).Length, Extension=extension, ImportStatus=AssetImportStatus.Imported, Image = metadata };
        project.Assets.Add(asset); _assetFiles[(project, asset.Id)] = sourcePath; return asset;
    }

    public string ImportAsset(WallpaperProject project, string sourcePath) => ImportImage(project, sourcePath)!.RelativePath;
    public void AddImage(WallpaperProject project, string sourcePath) { var asset = ImportImage(project, sourcePath)!; var item = new GameObject { Name = asset.Name }; item.Components.Add(new ImageComponent { AssetId = asset.Id }); project.Scene.Objects.Add(item); }
    public bool TryResolveAsset(WallpaperProject project, Guid assetId, out string path) { if (_assetFiles.TryGetValue((project, assetId), out var source) && File.Exists(source)) { path = source; return true; } path = string.Empty; return false; }
    public bool TryResolveAsset(WallpaperProject project, string reference, out string path) { if (Guid.TryParse(reference, out var id)) return TryResolveAsset(project, id, out path); var asset = project.Assets.FirstOrDefault(x => x.RelativePath.Equals(reference, StringComparison.OrdinalIgnoreCase)); if (asset is not null) return TryResolveAsset(project, asset.Id, out path); path = string.Empty; return false; }
    public bool DeleteAsset(WallpaperProject project, Guid id) { var asset = project.Assets.FirstOrDefault(x => x.Id == id); if (asset is null) return false; project.Assets.Remove(asset); _assetFiles.Remove((project, id)); return true; }
    public bool ReplaceAsset(WallpaperProject project,Guid id,string sourcePath)
    {
        var asset=project.Assets.FirstOrDefault(candidate=>candidate.Id==id); if (asset is null || !File.Exists(sourcePath) || Path.GetExtension(sourcePath).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp")) return false; var extension=Path.GetExtension(sourcePath).ToLowerInvariant(); var folder=ParentPath(asset.RelativePath); asset.Name=Path.GetFileNameWithoutExtension(sourcePath); asset.RelativePath=$"{folder}/{Path.GetFileName(sourcePath)}"; asset.Type=AssetType.Image; asset.Extension=extension; asset.FileSize=new FileInfo(sourcePath).Length; asset.Image=ReadMetadata(sourcePath); asset.IsAnimated=false; asset.Duration=null; asset.FrameCount=null; asset.FrameRate=null; asset.ImportStatus=AssetImportStatus.Imported; _assetFiles[(project,id)]=sourcePath; return true;
    }
    public bool RestoreAsset(WallpaperProject project,Asset snapshot,string? sourcePath)
    {
        if (project.Assets.Any(candidate=>candidate.Id==snapshot.Id)) return false; project.Assets.Add(CloneAsset(snapshot)); if (!string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath)) _assetFiles[(project,snapshot.Id)]=sourcePath; return true;
    }
    public static Asset CloneAsset(Asset source) => new() { Id=source.Id,Name=source.Name,Type=source.Type,RelativePath=source.RelativePath,FileSize=source.FileSize,Extension=source.Extension,IsAnimated=source.IsAnimated,Duration=source.Duration,FrameCount=source.FrameCount,FrameRate=source.FrameRate,ImportStatus=source.ImportStatus,Image=source.Image is null ? null : new ImageMetadata { Width=source.Image.Width,Height=source.Image.Height,Format=source.Image.Format,HasAlpha=source.Image.HasAlpha } };
    public bool RenameAsset(WallpaperProject project, Guid id, string name) { var asset = project.Assets.FirstOrDefault(x => x.Id == id); if (asset is null || !ValidName(name)) return false; var folder = ParentPath(asset.RelativePath); var extension = Path.GetExtension(asset.RelativePath); var fileName = Path.GetFileNameWithoutExtension(name.Trim()) + extension; if (project.Assets.Any(x => x.Id != id && ParentPath(x.RelativePath).Equals(folder, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(x.RelativePath).Equals(fileName, StringComparison.OrdinalIgnoreCase))) fileName = UniqueFileName(project, folder, fileName); asset.Name = Path.GetFileNameWithoutExtension(fileName); asset.RelativePath = $"{folder}/{fileName}"; return true; }

    public AssetFolder CreateFolder(WallpaperProject project, string parentPath, string name)
    {
        parentPath = NormalizeFolder(parentPath); if (!ValidName(name)) throw new InvalidDataException("Folder name is empty or contains invalid Windows characters."); var path = $"{parentPath}/{name.Trim()}"; if (project.AssetFolders.Any(x => x.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("A folder with this name already exists."); var folder = new AssetFolder { Name = name.Trim(), RelativePath = path }; project.AssetFolders.Add(folder); return folder;
    }
    public bool RenameFolder(WallpaperProject project, Guid id, string name) { var folder = project.AssetFolders.FirstOrDefault(x => x.Id == id); if (folder is null || !ValidName(name)) return false; var parent = ParentPath(folder.RelativePath); var target = $"{parent}/{name.Trim()}"; if (project.AssetFolders.Any(x => x.Id != id && x.RelativePath.Equals(target, StringComparison.OrdinalIgnoreCase))) return false; ReplaceFolderPrefix(project, folder.RelativePath, target); folder.Name = name.Trim(); return true; }
    public bool MoveAsset(WallpaperProject project, Guid id, string folderPath) { var asset = project.Assets.FirstOrDefault(x => x.Id == id); folderPath = NormalizeFolder(folderPath); if (asset is null || !FolderExists(project, folderPath)) return false; var name = Path.GetFileName(asset.RelativePath); if (project.Assets.Any(x => x.Id != id && x.RelativePath.Equals($"{folderPath}/{name}", StringComparison.OrdinalIgnoreCase))) name = UniqueFileName(project, folderPath, name); asset.RelativePath = $"{folderPath}/{name}"; asset.Name = Path.GetFileNameWithoutExtension(name); return true; }
    public bool MoveFolder(WallpaperProject project, Guid id, string targetParent) { var folder = project.AssetFolders.FirstOrDefault(x => x.Id == id); targetParent = NormalizeFolder(targetParent); if (folder is null || !FolderExists(project, targetParent) || targetParent.Equals(folder.RelativePath, StringComparison.OrdinalIgnoreCase) || targetParent.StartsWith(folder.RelativePath + "/", StringComparison.OrdinalIgnoreCase)) return false; var target = $"{targetParent}/{folder.Name}"; if (project.AssetFolders.Any(x => x.Id != id && x.RelativePath.Equals(target, StringComparison.OrdinalIgnoreCase))) return false; ReplaceFolderPrefix(project, folder.RelativePath, target); return true; }
    public bool DeleteFolder(WallpaperProject project, Guid id) { var folder = project.AssetFolders.FirstOrDefault(x => x.Id == id); if (folder is null) return false; var prefix = folder.RelativePath + "/"; var assets = project.Assets.Where(x => x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList(); foreach (var asset in assets) { project.Assets.Remove(asset); _assetFiles.Remove((project, asset.Id)); } project.AssetFolders.RemoveAll(x => x.RelativePath.Equals(folder.RelativePath, StringComparison.OrdinalIgnoreCase) || x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); return true; }
    public bool SetFolderColor(WallpaperProject project, Guid id, AssetFolderColor color) { var folder = project.AssetFolders.FirstOrDefault(x => x.Id == id); if (folder is null || !Enum.IsDefined(color) || folder.Color == color) return false; folder.Color = color; return true; }

    public void Save(WallpaperProject project, string destination)
    {
        if (project.Version != WallpaperProject.CurrentVersion) throw new InvalidDataException($"Unsupported project version: {project.Version}."); var fullPath = Path.GetFullPath(destination); Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!); var temporary = fullPath + ".tmp"; if (File.Exists(temporary)) File.Delete(temporary);
        using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create)) { var manifest = archive.CreateEntry("project.json", CompressionLevel.Optimal); using (var stream = manifest.Open()) JsonSerializer.Serialize(stream, project, JsonOptions); foreach (var folder in project.AssetFolders.OrderBy(x => x.RelativePath.Length)) archive.CreateEntry(folder.RelativePath.TrimEnd('/') + "/"); foreach (var asset in project.Assets) if (_assetFiles.TryGetValue((project, asset.Id), out var source) && File.Exists(source)) archive.CreateEntryFromFile(source, asset.RelativePath, CompressionLevel.Optimal); }
        File.Move(temporary, fullPath, true);
    }

    public LoadedProject Load(string source)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("Project was not found.", source); var working = Path.Combine(Path.GetTempPath(), "MawgliWallpaper", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(working);
        try { ZipFile.ExtractToDirectory(source, working); var manifest = Path.Combine(working, "project.json"); var project = JsonSerializer.Deserialize<WallpaperProject>(File.ReadAllText(manifest), JsonOptions) ?? throw new InvalidDataException("Project manifest is empty."); if (project.Version is < 1 or > WallpaperProject.CurrentVersion) throw new InvalidDataException($"Unsupported project version: {project.Version}."); if (project.Version == 1) foreach (var item in project.Scene.Objects) item.Transform.Size = new(project.Resolution.Width, project.Resolution.Height); if (project.Version < 3) MigrateLegacyAssets(project, working); NormalizeLegacyAbsoluteAssets(project); EnsureAssetFolders(project); project.Version = WallpaperProject.CurrentVersion; foreach (var asset in project.Assets) { asset.Extension=string.IsNullOrWhiteSpace(asset.Extension) ? Path.GetExtension(asset.RelativePath).ToLowerInvariant() : asset.Extension; if (_assetFiles.TryGetValue((project,asset.Id),out var external) && File.Exists(external)) { asset.ImportStatus=AssetImportStatus.Imported; continue; } var extracted = SafeAssetPath(working, asset.RelativePath); if (File.Exists(extracted)) { asset.ImportStatus=AssetImportStatus.Imported; _assetFiles[(project, asset.Id)] = extracted; } else asset.ImportStatus=AssetImportStatus.Missing; } return new LoadedProject(project, working); }
        catch { Directory.Delete(working, true); throw; }
    }

    private void MigrateLegacyAssets(WallpaperProject project, string working)
    {
        foreach (var image in project.Scene.Objects.SelectMany(x => x.Components).OfType<ImageComponent>().Where(x => x.AssetId == Guid.Empty && !string.IsNullOrWhiteSpace(x.AssetPath))) { var absolute=Path.IsPathFullyQualified(image.AssetPath); var path=absolute ? image.AssetPath : SafeAssetPath(working,image.AssetPath); var relative=absolute ? $"Assets/Images/{Path.GetFileName(image.AssetPath)}" : image.AssetPath; var asset = project.Assets.FirstOrDefault(x => x.RelativePath.Equals(relative, StringComparison.OrdinalIgnoreCase)); if (asset is null) { var exists=File.Exists(path); asset = new Asset { Name = Path.GetFileNameWithoutExtension(relative), Type = AssetType.Image, RelativePath = relative,Extension=Path.GetExtension(relative).ToLowerInvariant(),ImportStatus=exists ? AssetImportStatus.Imported : AssetImportStatus.Missing, FileSize = exists ? new FileInfo(path).Length : 0, Image = exists ? ReadMetadata(path) : null }; project.Assets.Add(asset); if (absolute && exists) _assetFiles[(project,asset.Id)]=path; } image.AssetId = asset.Id; image.AssetPath = string.Empty; }
    }
    private void NormalizeLegacyAbsoluteAssets(WallpaperProject project)
    {
        foreach (var asset in project.Assets.Where(asset=>Path.IsPathFullyQualified(asset.RelativePath)).ToList()) { var external=asset.RelativePath; var fileName=Path.GetFileName(external); var relative=$"Assets/Images/{fileName}"; if (project.Assets.Any(other=>other.Id!=asset.Id && other.RelativePath.Equals(relative,StringComparison.OrdinalIgnoreCase))) relative=$"Assets/Images/{UniqueFileName(project,"Assets/Images",fileName)}"; asset.RelativePath=relative; asset.Extension=Path.GetExtension(relative).ToLowerInvariant(); if (File.Exists(external)) _assetFiles[(project,asset.Id)]=external; }
    }
    private static string SafeAssetPath(string rootDirectory, string relativePath) { var root = Path.GetFullPath(rootDirectory) + Path.DirectorySeparatorChar; var path = Path.GetFullPath(Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar))); if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Asset path escapes the project archive."); return path; }
    private static ImageMetadata ReadMetadata(string path) { var format = Path.GetExtension(path).TrimStart('.').ToUpperInvariant(); try { using var image = Image.FromFile(path); return new() { Width = image.Width, Height = image.Height, Format = format, HasAlpha = Image.IsAlphaPixelFormat(image.PixelFormat) || Image.IsExtendedPixelFormat(image.PixelFormat) }; } catch (OutOfMemoryException) { return new() { Format = format }; } catch (ArgumentException) { return new() { Format = format }; } }
    private static string UniqueFileName(WallpaperProject project, string folder, string fileName) { var stem = Path.GetFileNameWithoutExtension(fileName); var extension = Path.GetExtension(fileName); var index = 1; string candidate; do candidate = $"{stem}_{index++}{extension}"; while (project.Assets.Any(x => x.RelativePath.Equals($"{folder}/{candidate}", StringComparison.OrdinalIgnoreCase))); return candidate; }
    private static string NormalizeFolder(string path) { path = path.Replace('\\', '/').Trim('/'); if (path.Length == 0) return "Assets"; if (!path.Equals("Assets", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Asset folder must be inside Assets."); return path; }
    private static string ParentPath(string path) { var normalized = path.Replace('\\', '/').Trim('/'); var index = normalized.LastIndexOf('/'); return index < 0 ? "Assets" : normalized[..index]; }
    private static bool FolderExists(WallpaperProject project, string path) => path.Equals("Assets", StringComparison.OrdinalIgnoreCase) || project.AssetFolders.Any(x => x.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase));
    private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('/') && !name.Contains('\\');
    private static void EnsureAssetFolders(WallpaperProject project) { foreach (var asset in project.Assets) { var folder = ParentPath(asset.RelativePath); var parts = folder.Split('/'); var path = parts[0]; for (var index = 1; index < parts.Length; index++) { path += "/" + parts[index]; if (!project.AssetFolders.Any(x => x.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase))) project.AssetFolders.Add(new AssetFolder { Name = parts[index], RelativePath = path }); } } }
    private static void ReplaceFolderPrefix(WallpaperProject project, string oldPath, string newPath) { foreach (var item in project.AssetFolders.Where(x => x.RelativePath.Equals(oldPath, StringComparison.OrdinalIgnoreCase) || x.RelativePath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase))) { item.RelativePath = newPath + item.RelativePath[oldPath.Length..]; if (item.RelativePath.Equals(newPath, StringComparison.OrdinalIgnoreCase)) item.Name = Path.GetFileName(newPath); } foreach (var asset in project.Assets.Where(x => x.RelativePath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase))) asset.RelativePath = newPath + asset.RelativePath[oldPath.Length..]; }
}
