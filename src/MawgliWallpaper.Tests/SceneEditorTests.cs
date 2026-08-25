using System.IO.Compression;
using System.Text.Json;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class SceneEditorTests
{
    [Fact]
    public void NewScene_IsEmpty() => Assert.Empty(new Scene().Objects);

    [Fact]
    public void AddMultipleImages_CreatesIndependentObjectsAndSafeNames()
    {
        var editor = new SceneEditor(new Scene());
        var a = editor.AddImage("assets/cat.png", "Cat", new(200, 100)); var b = editor.AddImage("assets/cat.png", "Cat", new(200, 100)); var c = editor.AddImage("assets/moon.png", "Moon", new(50, 50));
        Assert.Equal(3, editor.Scene.Objects.Count); Assert.Equal("Cat 2", b.Name); Assert.NotEqual(a.Id, b.Id); Assert.Equal("assets/moon.png", c.GetComponent<ImageComponent>()!.AssetPath);
    }

    [Fact]
    public void DeleteAndUndo_RestoresObjectIdentityDataAndOrder()
    {
        var editor = ThreeObjects(); var removed = editor.Scene.Objects[1]; var id = removed.Id;
        Assert.True(editor.Delete(id)); Assert.Equal(["A", "C"], editor.Scene.Objects.Select(x => x.Name));
        Assert.True(editor.Undo()); var restored = editor.Scene.Objects[1]; Assert.Equal(id, restored.Id); Assert.Equal("B", restored.Name); Assert.NotNull(restored.GetComponent<ImageComponent>());
        Assert.True(editor.Redo()); Assert.Equal(["A", "C"], editor.Scene.Objects.Select(x => x.Name));
    }

    [Fact]
    public void RenameTransformAndUndo_WorkAsCommands()
    {
        var editor = ThreeObjects(); var item = editor.Scene.Objects[0];
        Assert.True(editor.Rename(item.Id, "Background"));
        Assert.True(editor.SetTransform(item.Id, new Transform { Position = new(10, 20), Size = new(800, 600), Scale = new(1.2f, .8f), Rotation = 45, Opacity = .6f }));
        var changed = editor.Scene.Objects[0]; Assert.Equal("Background", changed.Name); Assert.Equal(new Vector2(10, 20), changed.Transform.Position); Assert.Equal(new Vector2(800, 600), changed.Transform.Size); Assert.Equal(45, changed.Transform.Rotation); Assert.Equal(.6f, changed.Transform.Opacity);
        Assert.True(editor.Undo()); Assert.Equal(Vector2.Zero, editor.Scene.Objects[0].Transform.Position); Assert.True(editor.Undo()); Assert.Equal("A", editor.Scene.Objects[0].Name);
    }

    [Fact]
    public void MoveUpAndDown_FollowVisualListDirectionAndAreUndoable()
    {
        var editor = ThreeObjects(); var b = editor.Scene.Objects[1];
        Assert.True(editor.MoveUp(b.Id)); Assert.Equal(["B", "A", "C"], editor.Scene.Objects.Select(x => x.Name));
        Assert.Equal(b.Id, editor.Scene.Objects[0].Id);
        Assert.False(editor.MoveUp(b.Id));
        Assert.True(editor.Undo()); Assert.Equal(["A", "B", "C"], editor.Scene.Objects.Select(x => x.Name));
        Assert.True(editor.Redo()); Assert.Equal(["B", "A", "C"], editor.Scene.Objects.Select(x => x.Name));
        Assert.True(editor.MoveDown(b.Id)); Assert.Equal(["A", "B", "C"], editor.Scene.Objects.Select(x => x.Name));
        Assert.True(editor.MoveDown(b.Id)); Assert.Equal(["A", "C", "B"], editor.Scene.Objects.Select(x => x.Name));
        Assert.Equal(b.Id, editor.Scene.Objects[2].Id);
        Assert.False(editor.MoveDown(b.Id));
    }

    [Fact]
    public void Duplicate_CopiesDataButCreatesNewId()
    {
        var editor = ThreeObjects(); var original = editor.Scene.Objects[0]; original.Transform.Position = new(5, 8); original.Transform.Rotation = 12;
        var copy = editor.Duplicate(original.Id)!;
        Assert.NotEqual(original.Id, copy.Id); Assert.Equal(original.Transform.Position, copy.Transform.Position); Assert.Equal(original.Transform.Rotation, copy.Transform.Rotation); Assert.Equal(original.GetComponent<ImageComponent>()!.AssetPath, copy.GetComponent<ImageComponent>()!.AssetPath);
    }

    [Fact]
    public void ExternalDragChange_IsUndoable()
    {
        var editor = ThreeObjects(); var before = editor.Capture(); editor.Scene.Objects[0].Transform.Position = new(400, 250); editor.CommitExternalChange(before);
        Assert.True(editor.Undo()); Assert.Equal(Vector2.Zero, editor.Scene.Objects[0].Transform.Position);
    }

    [Fact]
    public void SaveLoad_RoundTripsCompleteMultiObjectScene()
    {
        var root = Path.Combine(Path.GetTempPath(), "MawgliSceneTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var asset = Path.Combine(root, "image.png"); File.WriteAllBytes(asset, [137, 80, 78, 71]); var archive = new ProjectArchive(); var project = archive.CreateProject("Scene");
            var assetPath = archive.ImportAsset(project, asset); var editor = new SceneEditor(project.Scene);
            var a = editor.AddImage(assetPath, "Background", new(1920, 1080)); var b = editor.AddImage(assetPath, "Character", new(500, 400)); var c = editor.AddImage(assetPath, "Moon", new(200, 200));
            editor.SetTransform(b.Id, new Transform { Position = new(420, 180), Size = new(500, 400), Rotation = 5, Opacity = .9f }); editor.MoveUp(c.Id);
            var path = Path.Combine(root, "scene.mwp"); archive.Save(project, path); using var loaded = archive.Load(path);
            Assert.Equal(WallpaperProject.CurrentVersion, loaded.Project.Version); Assert.Equal(3, loaded.Project.Scene.Objects.Count); Assert.Equal([a.Id, c.Id, b.Id], loaded.Project.Scene.Objects.Select(x => x.Id));
            var character = loaded.Project.Scene.Objects.Single(x => x.Id == b.Id); Assert.Equal(new Vector2(420, 180), character.Transform.Position); Assert.Equal(new Vector2(500, 400), character.Transform.Size); Assert.Equal(5, character.Transform.Rotation); Assert.Equal(.9f, character.Transform.Opacity);
            using var zip = ZipFile.OpenRead(path); Assert.Single(zip.Entries.Where(x => x.FullName == assetPath));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Version1Project_IsMigratedToVersion2SceneSize()
    {
        var root = Path.Combine(Path.GetTempPath(), "MawgliV1Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); var path = Path.Combine(root, "old.mwp");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) { var entry = zip.CreateEntry("project.json"); using var writer = new StreamWriter(entry.Open()); writer.Write("{\"version\":1,\"name\":\"Old\",\"resolution\":{\"width\":1920,\"height\":1080},\"scene\":{\"objects\":[{\"id\":\"11111111-1111-1111-1111-111111111111\",\"name\":\"Image 1\",\"transform\":{},\"components\":[]}]}}"); }
            using var loaded = new ProjectArchive().Load(path); Assert.Equal(WallpaperProject.CurrentVersion, loaded.Project.Version); Assert.Equal(new Vector2(1920, 1080), loaded.Project.Scene.Objects[0].Transform.Size);
        }
        finally { Directory.Delete(root, true); }
    }

    private static SceneEditor ThreeObjects()
    {
        var editor = new SceneEditor(new Scene()); editor.AddImage("assets/a.png", "A", new(10, 10)); editor.AddImage("assets/b.png", "B", new(10, 10)); editor.AddImage("assets/c.png", "C", new(10, 10)); return editor;
    }
}
