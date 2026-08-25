using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using MawgliWallpaper.Core;
using MawgliWallpaper.Editor;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class AssetFolderTests
{
    [Fact]
    public void NestedFoldersRenameMoveAssetsAndRejectCyclesWithoutChangingAssetIds()
    {
        using var scope = new FolderScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Folders");
        var characters = manager.CreateFolder(project, "Assets", "Characters"); var pirates = manager.CreateFolder(project, characters.RelativePath, "Pirates"); var backgrounds = manager.CreateFolder(project, "Assets", "Backgrounds");
        var asset = manager.ImportImage(project, scope.Image("Tizian.png"), folderPath: pirates.RelativePath)!; var id = asset.Id;
        Assert.True(manager.RenameFolder(project, pirates.Id, "Captains")); Assert.Equal(id, asset.Id); Assert.Equal("Assets/Characters/Captains/Tizian.png", asset.RelativePath);
        Assert.True(manager.MoveAsset(project, asset.Id, backgrounds.RelativePath)); Assert.Equal(id, asset.Id); Assert.Equal("Assets/Backgrounds/Tizian.png", asset.RelativePath);
        Assert.False(manager.MoveFolder(project, characters.Id, project.AssetFolders.Single(x => x.Name == "Captains").RelativePath));
        Assert.Equal(id, asset.Id);
    }

    [Fact]
    public void FolderMoveUpdatesCompleteHierarchyAndAllAssetPaths()
    {
        using var scope = new FolderScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Move");
        var target = manager.CreateFolder(project, "Assets", "Target"); var parent = manager.CreateFolder(project, "Assets", "Parent"); var child = manager.CreateFolder(project, parent.RelativePath, "Child"); var asset = manager.ImportImage(project, scope.Image("Nested.bmp"), folderPath: child.RelativePath)!; var id = asset.Id;
        Assert.True(manager.MoveFolder(project, parent.Id, target.RelativePath)); Assert.Equal("Assets/Target/Parent/Child", child.RelativePath); Assert.Equal("Assets/Target/Parent/Child/Nested.bmp", asset.RelativePath); Assert.Equal(id, asset.Id);
    }

    [Fact]
    public void SearchSaveLoadEmptyFoldersAndDirectFolderImportRoundTrip()
    {
        using var scope = new FolderScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("RoundTrip"); var characters = manager.CreateFolder(project, "Assets", "Characters"); var pirates = manager.CreateFolder(project, characters.RelativePath, "Pirates"); manager.CreateFolder(project, "Assets", "Empty");
        var asset = manager.ImportImage(project, scope.Image("Captain.png"), folderPath: pirates.RelativePath)!; var sceneObject = new SceneEditor(project.Scene).AddImage(asset.Id, "Captain", new(16, 10));
        Assert.Equal(asset.Id, manager.Search(project, "capt").Single().Id); var path = Path.Combine(scope.Root, "folders.mwp"); archive.Save(project, path);
        using (var zip = ZipFile.OpenRead(path)) Assert.Contains(zip.Entries, x => x.FullName == "Assets/Empty/");
        using var loaded = archive.Load(path); Assert.Contains(loaded.Project.AssetFolders, x => x.RelativePath == "Assets/Characters/Pirates"); Assert.Equal(asset.Id, loaded.Project.Assets.Single(x => x.Name == "Captain").Id); Assert.Equal(asset.Id, loaded.Project.Scene.Objects.Single(x => x.Id == sceneObject.Id).GetComponent<ImageComponent>()!.AssetId);
    }

    [Fact]
    public void FolderValidationDeletionAndInspectorPropertiesAreComplete()
    {
        using var scope = new FolderScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Inspector"); var folder = manager.CreateFolder(project, "Assets", "UI");
        Assert.Throws<InvalidDataException>(() => manager.CreateFolder(project, "Assets", "UI")); Assert.Throws<InvalidDataException>(() => manager.CreateFolder(project, "Assets", "Bad/Name"));
        var asset = manager.ImportImage(project, scope.Image("Icon.png"), folderPath: folder.RelativePath)!; var info = AssetInspectorInfo.From(asset); Assert.Equal(asset.Name, info.Name); Assert.Equal("Image", info.Type); Assert.Equal(asset.RelativePath, info.Path); Assert.Equal(16, info.Width); Assert.Equal(10, info.Height); Assert.Equal("PNG", info.Format); Assert.True(info.HasAlpha); Assert.True(info.FileSize > 0); Assert.Equal(asset.Id, info.AssetId);
        Assert.True(manager.DeleteFolder(project, folder.Id)); Assert.Empty(project.Assets); Assert.DoesNotContain(project.AssetFolders, x => x.Id == folder.Id);
    }

    [Fact]
    public void LoadReconstructsFolderRegistryForProjectsSavedBeforeFolderSupport()
    {
        using var scope = new FolderScope(); var archive = new ProjectArchive(); var project = archive.CreateProject("Legacy Folders"); var asset = archive.ImportImage(project, scope.Image("Legacy.png"))!;
        project.AssetFolders.Clear(); var path = Path.Combine(scope.Root, "legacy-folders.mwp"); archive.Save(project, path);
        using var loaded = archive.Load(path); Assert.Contains(loaded.Project.AssetFolders, x => x.RelativePath == "Assets/Images"); Assert.Equal(asset.Id, loaded.Project.Assets.Single().Id);
    }

    private sealed class FolderScope : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "MawgliFolderTests", Guid.NewGuid().ToString("N"));
        public FolderScope() => Directory.CreateDirectory(Root);
        public string Image(string name) { var path = Path.Combine(Root, name); using var bitmap = new Bitmap(16, 10, PixelFormat.Format32bppArgb); using var graphics = System.Drawing.Graphics.FromImage(bitmap); graphics.Clear(Color.FromArgb(128, 20, 40, 60)); bitmap.Save(path, Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? ImageFormat.Png : ImageFormat.Bmp); return path; }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
}
