using System.Text.Json;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class AssetFolderColorTests
{
    [Fact]
    public void FolderColorsAreIndependentMetadataAndSurviveRenameMoveSaveLoad()
    {
        var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Colors"); var target = manager.CreateFolder(project, "Assets", "Target"); var parent = manager.CreateFolder(project, "Assets", "Characters"); var child = manager.CreateFolder(project, parent.RelativePath, "Pirates");
        Assert.Equal(AssetFolderColor.Default, parent.Color); Assert.Equal(AssetFolderColor.Default, child.Color);
        var asset = new Asset { Name = "Tizian", RelativePath = $"{child.RelativePath}/Tizian.png", Type = AssetType.Image }; project.Assets.Add(asset); var sceneObject = new SceneEditor(project.Scene).AddImage(asset.Id, asset.Name, new(100, 100)); var sceneBefore = JsonSerializer.Serialize(project.Scene); var assetPath = asset.RelativePath;
        Assert.True(manager.SetFolderColor(project, parent.Id, AssetFolderColor.Blue)); Assert.True(manager.SetFolderColor(project, child.Id, AssetFolderColor.Purple)); Assert.Equal(AssetFolderColor.Blue, parent.Color); Assert.Equal(AssetFolderColor.Purple, child.Color); Assert.Equal(assetPath, asset.RelativePath); Assert.Equal(asset.Id, sceneObject.GetComponent<ImageComponent>()!.AssetId); Assert.Equal(sceneBefore, JsonSerializer.Serialize(project.Scene));
        Assert.True(manager.RenameFolder(project, child.Id, "Captains")); Assert.Equal(AssetFolderColor.Purple, child.Color); Assert.True(manager.MoveFolder(project, parent.Id, target.RelativePath)); Assert.Equal(AssetFolderColor.Blue, parent.Color); Assert.Equal(AssetFolderColor.Purple, child.Color);
        var path = Path.Combine(Path.GetTempPath(), $"mawgli-folder-colors-{Guid.NewGuid():N}.mwp"); try { archive.Save(project, path); using var loaded = archive.Load(path); Assert.Equal(AssetFolderColor.Blue, loaded.Project.AssetFolders.Single(x => x.Id == parent.Id).Color); Assert.Equal(AssetFolderColor.Purple, loaded.Project.AssetFolders.Single(x => x.Id == child.Id).Color); } finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void FolderColorUsesExistingUndoRedoStackWithoutChangingSceneOrPath()
    {
        var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Undo Color"); var folder = manager.CreateFolder(project, "Assets", "UI"); var editor = new SceneEditor(project.Scene); var sceneBefore = JsonSerializer.Serialize(project.Scene); var pathBefore = folder.RelativePath;
        editor.ExecuteExternalChange(() => manager.SetFolderColor(project, folder.Id, AssetFolderColor.Red), () => manager.SetFolderColor(project, folder.Id, AssetFolderColor.Default)); Assert.Equal(AssetFolderColor.Red, folder.Color); Assert.True(editor.CanUndo);
        Assert.True(editor.Undo()); Assert.True(editor.LastChangeWasExternal); Assert.Equal(AssetFolderColor.Default, folder.Color); Assert.True(editor.Redo()); Assert.True(editor.LastChangeWasExternal); Assert.Equal(AssetFolderColor.Red, folder.Color);
        Assert.Equal(pathBefore, folder.RelativePath); Assert.Equal(sceneBefore, JsonSerializer.Serialize(project.Scene));
    }

    [Fact]
    public void AllSixUserColorsRoundTripIndependently()
    {
        var archive = new ProjectArchive(); var manager = new AssetManager(archive); var project = archive.CreateProject("Palette"); var colors = new[] { AssetFolderColor.Blue, AssetFolderColor.Green, AssetFolderColor.Yellow, AssetFolderColor.Orange, AssetFolderColor.Red, AssetFolderColor.Purple };
        foreach (var color in colors) { var folder = manager.CreateFolder(project, "Assets", color.ToString()); Assert.True(manager.SetFolderColor(project, folder.Id, color)); }
        var path = Path.Combine(Path.GetTempPath(), $"mawgli-folder-palette-{Guid.NewGuid():N}.mwp"); try { archive.Save(project, path); using var loaded = archive.Load(path); Assert.Equal(colors.OrderBy(x => x), loaded.Project.AssetFolders.Where(x => colors.Contains(x.Color)).Select(x => x.Color).OrderBy(x => x)); } finally { if (File.Exists(path)) File.Delete(path); }
    }
}
