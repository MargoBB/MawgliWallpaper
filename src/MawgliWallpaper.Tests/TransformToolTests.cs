using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class TransformToolTests
{
    [Fact]
    public void NewTextClockAndDateAreBlackWithoutChangingComponentFallback()
    {
        var editor = new SceneEditor(new Scene());
        Assert.Equal(new RgbaColor(0, 0, 0), editor.AddText().GetComponent<TextComponent>()!.Color);
        Assert.Equal(new RgbaColor(0, 0, 0), editor.AddClock().GetComponent<ClockComponent>()!.Color);
        Assert.Equal(new RgbaColor(0, 0, 0), editor.AddDate().GetComponent<DateComponent>()!.Color);
        Assert.Equal(RgbaColor.White, new ClockComponent().Color);
    }

    [Fact]
    public void OneMoveGestureCreatesOneUndoAndRedoForEveryObjectType()
    {
        foreach (var create in Creators())
        {
            var editor = new SceneEditor(new Scene()); var item = create(editor); item.Transform.Position = new(10, 20); var before = editor.Capture(); var tool = new TransformTool();
            tool.Begin(item, TransformOperation.Move, new(100, 100)); tool.Update(new(110, 120)); tool.Update(new(130, 140)); tool.End(); editor.CommitExternalChange(before);
            Assert.Equal(new Vector2(40, 60), item.Transform.Position);
            Assert.True(editor.Undo()); Assert.Equal(new Vector2(10, 20), editor.Scene.Objects.Single().Transform.Position);
            Assert.True(editor.Redo()); Assert.Equal(new Vector2(40, 60), editor.Scene.Objects.Single().Transform.Position);
        }
    }

    [Fact]
    public void ResizeAndRotateUseTheSelectedGameObjectTransformForEveryObjectType()
    {
        foreach (var create in Creators())
        {
            var editor = new SceneEditor(new Scene()); var item = create(editor); item.Transform.Position = new(10, 20); item.Transform.Size = new(100, 50); var tool = new TransformTool();
            tool.Begin(item, TransformOperation.BottomRight, new(110, 70)); tool.Update(new(140, 90)); tool.End();
            Assert.Equal(new Vector2(130, 70), item.Transform.Size); Assert.Equal(new Vector2(10, 20), item.Transform.Position);
            tool.Begin(item, TransformOperation.Rotate, new(75, 0)); tool.Update(new(150, 55)); tool.End();
            Assert.NotEqual(0, item.Transform.Rotation);
        }
    }

    [Fact]
    public void CanvasTransformsRoundTripThroughMwp()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var archive = new ProjectArchive(); var project = archive.CreateProject("Transforms"); var editor = new SceneEditor(project.Scene); var clock = editor.AddClock();
            clock.Transform.Position = new(500, 300); clock.Transform.Size = new(320, 90); clock.Transform.Rotation = 27;
            var path = Path.Combine(root, "transforms.mwp"); archive.Save(project, path); using var loaded = archive.Load(path); var actual = loaded.Project.Scene.Objects.Single().Transform;
            Assert.Equal(new Vector2(500, 300), actual.Position); Assert.Equal(new Vector2(320, 90), actual.Size); Assert.Equal(27, actual.Rotation);
        }
        finally { Directory.Delete(root, true); }
    }

    private static IEnumerable<Func<SceneEditor, GameObject>> Creators()
    {
        yield return editor => editor.AddImage("assets/image.png", "Image", new(100, 50));
        yield return editor => editor.AddText();
        yield return editor => editor.AddClock();
        yield return editor => editor.AddDate();
    }
}
