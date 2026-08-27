using System.Drawing;
using System.Drawing.Imaging;
using MawgliWallpaper.Core;
using MawgliWallpaper.Editor;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class AssetBrowserDragDropTests
{
    [Fact]
    public void CanvasDropCreatesCenteredImageWithStableAssetReferenceAndUniqueNames()
    {
        using var scope = new ImageScope(); var archive = new ProjectArchive(); var project = archive.CreateProject("Drop"); var asset = archive.ImportImage(project, scope.Path)!; var editor = new SceneEditor(project.Scene);
        var first = AssetSceneDropService.CreateImage(editor, asset, new Vector2(500, 300)); var second = AssetSceneDropService.CreateImage(editor, asset);
        Assert.Equal(new Vector2(480, 285), first.Transform.Position); Assert.Equal(asset.Id, first.GetComponent<ImageComponent>()!.AssetId); Assert.Equal("Drop", first.Name); Assert.Equal("Drop 2", second.Name); Assert.Equal(asset.Id, second.GetComponent<ImageComponent>()!.AssetId);
    }

    [Fact]
    public void TreeSupportsUnlimitedExpansionCollapseAndSearchInsideCollapsedFolders()
    {
        using var scope = new ImageScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Tree"); var characters = manager.CreateFolder(project, "Assets", "Characters"); var pirates = manager.CreateFolder(project, characters.RelativePath, "Pirates"); var ships = manager.CreateFolder(project, pirates.RelativePath, "Ships"); var asset = manager.ImportImage(project, scope.Path, folderPath: ships.RelativePath)!;
        var collapsed = AssetTreeBuilder.Build(project, "Assets", new HashSet<Guid>()); Assert.Contains(collapsed, x => x.Id == characters.Id); Assert.DoesNotContain(collapsed, x => x.Id == pirates.Id);
        var expanded = AssetTreeBuilder.Build(project, "Assets", new HashSet<Guid> { characters.Id, pirates.Id, ships.Id }); Assert.Equal(3, expanded.Single(x => x.Id == asset.Id).Depth); Assert.True(expanded.Single(x => x.Id == characters.Id).IsExpanded);
        var search = AssetTreeBuilder.Build(project, "Assets", new HashSet<Guid>(), "drop"); Assert.Equal(asset.Id, Assert.Single(search).Id);
    }

    [Fact]
    public void ExpandabilityUpdatesImmediatelyWhenAssetsAndChildFoldersMoveOrDisappear()
    {
        using var scope = new ImageScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Dynamic Tree"); var folderA = manager.CreateFolder(project, "Assets", "A"); var folderB = manager.CreateFolder(project, "Assets", "B");
        Assert.False(AssetTreeBuilder.HasChildren(project, folderA)); Assert.False(AssetTreeBuilder.HasChildren(project, folderB));
        var asset = manager.ImportImage(project, scope.Path, folderPath: folderA.RelativePath)!; Assert.True(AssetTreeBuilder.HasChildren(project, folderA));
        Assert.True(manager.MoveAsset(project, asset.Id, folderB.RelativePath)); Assert.False(AssetTreeBuilder.HasChildren(project, folderA)); Assert.True(AssetTreeBuilder.HasChildren(project, folderB));
        Assert.True(manager.Delete(project, asset.Id)); Assert.False(AssetTreeBuilder.HasChildren(project, folderB));
        var child = manager.CreateFolder(project, folderA.RelativePath, "Child"); Assert.True(AssetTreeBuilder.HasChildren(project, folderA)); Assert.True(manager.MoveFolder(project, child.Id, folderB.RelativePath)); Assert.False(AssetTreeBuilder.HasChildren(project, folderA)); Assert.True(AssetTreeBuilder.HasChildren(project, folderB));
    }

    [Fact]
    public void MoveAndSaveLoadPreserveAssetIdSceneReferenceAndRuntimeResolution()
    {
        using var scope = new ImageScope(); var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Move Runtime"); var source = manager.CreateFolder(project, "Assets", "Source"); var target = manager.CreateFolder(project, "Assets", "Target"); var child = manager.CreateFolder(project, source.RelativePath, "Nested"); var asset = manager.ImportImage(project, scope.Path, folderPath: child.RelativePath)!; var originalId = asset.Id; var item = AssetSceneDropService.CreateImage(new SceneEditor(project.Scene), asset);
        Assert.True(manager.MoveFolder(project, source.Id, target.RelativePath)); Assert.Equal(originalId, asset.Id); Assert.Equal(originalId, item.GetComponent<ImageComponent>()!.AssetId); Assert.Equal("Assets/Target/Source/Nested/Drop.png", asset.RelativePath);
        var path = System.IO.Path.Combine(scope.Root, "moved.mwp"); archive.Save(project, path); using var loaded = archive.Load(path); var loadedAsset = Assert.Single(loaded.Project.Assets); Assert.Equal(originalId, loadedAsset.Id); Assert.Equal(originalId, Assert.Single(loaded.Project.Scene.Objects).GetComponent<ImageComponent>()!.AssetId); Assert.True(archive.TryResolveAsset(loaded.Project, originalId, out var resolved)); Assert.True(File.Exists(resolved));
    }

    private sealed class ImageScope : IDisposable
    {
        public string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MawgliAssetDropTests", Guid.NewGuid().ToString("N"));
        public string Path { get; }
        public ImageScope() { Directory.CreateDirectory(Root); Path = System.IO.Path.Combine(Root, "Drop.png"); using var bitmap = new Bitmap(40, 30, PixelFormat.Format32bppArgb); bitmap.Save(Path, ImageFormat.Png); }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
}
