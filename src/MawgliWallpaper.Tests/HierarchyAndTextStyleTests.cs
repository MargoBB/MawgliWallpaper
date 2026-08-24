using System.Text.Json;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class HierarchyAndTextStyleTests
{
    [Fact]
    public void ReorderChangesSceneRenderOrderWithOneUndoRedoAction()
    {
        var editor = new SceneEditor(new Scene()); var background = editor.AddImage("background", "Background", new(1, 1)); var character = editor.AddImage("character", "Character", new(1, 1)); var clock = editor.AddClock(); var date = editor.AddDate();
        Assert.True(editor.Reorder(clock.Id, 1));
        Assert.Equal(new[] { background.Id, clock.Id, character.Id, date.Id }, editor.Scene.Objects.Select(x => x.Id));
        Assert.True(editor.Undo()); Assert.Equal(new[] { background.Id, character.Id, clock.Id, date.Id }, editor.Scene.Objects.Select(x => x.Id));
        Assert.True(editor.Redo()); Assert.Equal(new[] { background.Id, clock.Id, character.Id, date.Id }, editor.Scene.Objects.Select(x => x.Id));
        Assert.All(editor.Scene.Objects, item => Assert.NotNull(item.Transform));
    }

    [Fact]
    public void CombinedTextStylesRoundTripForAllTextualWidgets()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var archive = new ProjectArchive(); var project = archive.CreateProject("Styles"); var editor = new SceneEditor(project.Scene);
            var text = editor.AddText().GetComponent<TextComponent>()!; text.Style = Style(true, true, true);
            var clock = editor.AddClock().GetComponent<ClockComponent>()!; clock.Style = Style(true, false, false);
            var date = editor.AddDate().GetComponent<DateComponent>()!; date.Style = Style(false, true, true);
            var path = Path.Combine(root, "styles.mwp"); archive.Save(project, path); using var loaded = archive.Load(path);
            var styles = loaded.Project.Scene.Objects.Select(x => x.Components.OfType<TextualComponent>().Single().Style).ToArray();
            Assert.True(styles[0].Bold && styles[0].Italic && styles[0].Underline); Assert.True(styles[1].Bold); Assert.False(styles[1].Italic); Assert.True(styles[2].Italic && styles[2].Underline);
            Assert.All(styles, style => { Assert.Equal("Arial", style.FontFamily); Assert.Equal(36, style.FontSize); Assert.Equal(new RgbaColor(10, 20, 30), style.Color); Assert.Equal(TextAlignment.Right, style.Alignment); });
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void LegacyFlatTextFieldsLoadIntoSharedStyleWithFlagsOff()
    {
        const string json = """
        {"version":2,"name":"Legacy","resolution":{"width":1920,"height":1080},"scene":{"objects":[{"id":"11111111-1111-1111-1111-111111111111","name":"Clock","enabled":true,"transform":{"position":{"x":0,"y":0},"size":{"x":300,"y":90},"scale":{"x":1,"y":1},"rotation":0,"opacity":1},"components":[{"$type":"clock","enabled":true,"format":"HH:mm","fontFamily":"Arial","fontSize":42,"color":{"r":1,"g":2,"b":3,"a":255},"alignment":2}]}]}}
        """;
        var project = JsonSerializer.Deserialize<WallpaperProject>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!; var style = project.Scene.Objects.Single().GetComponent<ClockComponent>()!.Style;
        Assert.Equal("Arial", style.FontFamily); Assert.Equal(42, style.FontSize); Assert.Equal(new RgbaColor(1, 2, 3), style.Color); Assert.Equal(TextAlignment.Right, style.Alignment);
        Assert.False(style.Bold); Assert.False(style.Italic); Assert.False(style.Underline);
    }

    private static TextStyle Style(bool bold, bool italic, bool underline) => new() { FontFamily = "Arial", FontSize = 36, Color = new RgbaColor(10, 20, 30), Alignment = TextAlignment.Right, Bold = bold, Italic = italic, Underline = underline };
}
