using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;
using MawgliWallpaper.Graphics;

namespace MawgliWallpaper.Tests;

public sealed class WidgetTests
{
    [Theory]
    [InlineData("Left", TextAlignment.Left, Vortice.DirectWrite.TextAlignment.Leading)]
    [InlineData("Center", TextAlignment.Center, Vortice.DirectWrite.TextAlignment.Center)]
    [InlineData("Right", TextAlignment.Right, Vortice.DirectWrite.TextAlignment.Trailing)]
    public void AlignmentMapsExplicitlyFromInspectorValueToRenderer(string inspectorValue, TextAlignment expected, Vortice.DirectWrite.TextAlignment rendered)
    {
        Assert.True(WidgetFormatter.TryParseAlignment(inspectorValue, out var model));
        Assert.Equal(expected, model);
        Assert.Equal(rendered, TextAlignmentMapping.ToDirectWrite(model));
    }

    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    public void ClockAlignmentRoundTripsThroughProject(TextAlignment alignment)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var archive = new ProjectArchive(); var project = archive.CreateProject("Alignment"); var clock = new SceneEditor(project.Scene).AddClock(); clock.GetComponent<ClockComponent>()!.Alignment = alignment;
            var path = Path.Combine(root, "alignment.mwp"); archive.Save(project, path);
            using var loaded = archive.Load(path);
            Assert.Equal(alignment, loaded.Project.Scene.Objects.Single().GetComponent<ClockComponent>()!.Alignment);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CreatesIndependentWidgetsAndSupportsUndoRedoAndDuplicate()
    {
        var editor = new SceneEditor(new Scene());
        var text1 = editor.AddText(); var text2 = editor.AddText(); var clock1 = editor.AddClock(); var clock2 = editor.AddClock(); var date = editor.AddDate();
        text1.Transform.Position = new(10, 20); text2.Transform.Position = new(30, 40);
        Assert.Equal(5, editor.Scene.Objects.Count); Assert.NotEqual(text1.Id, text2.Id); Assert.NotEqual(clock1.Id, clock2.Id);
        Assert.Equal("Text 2", text2.Name); Assert.NotEqual(text1.Transform.Position, text2.Transform.Position);
        Assert.True(editor.UpdateComponent<TextComponent>(text1.Id, x => { x.Content = "Title"; x.FontSize = 64; x.Color = new(1, 2, 3, 4); x.Alignment = TextAlignment.Right; }));
        Assert.Equal("Title", text1.GetComponent<TextComponent>()!.Content);
        Assert.True(editor.Undo()); Assert.Equal("Hello World", editor.Scene.Objects.Single(x => x.Id == text1.Id).GetComponent<TextComponent>()!.Content);
        Assert.True(editor.Redo()); Assert.Equal("Title", editor.Scene.Objects.Single(x => x.Id == text1.Id).GetComponent<TextComponent>()!.Content);
        var copy = editor.Duplicate(clock1.Id)!; Assert.NotEqual(clock1.Id, copy.Id); Assert.Equal(clock1.GetComponent<ClockComponent>()!.Format, copy.GetComponent<ClockComponent>()!.Format);
        Assert.NotNull(date.GetComponent<DateComponent>());
    }

    [Fact]
    public void FormatsClockDateCulturesInvalidValuesAndMidnight()
    {
        var before = new DateTime(2026, 8, 24, 23, 59, 59); var after = before.AddSeconds(1);
        var clock = new ClockComponent { Format = "HH:mm" };
        Assert.Equal("23:59", WidgetFormatter.Clock(clock, new FixedTimeProvider(before))); Assert.Equal("00:00", WidgetFormatter.Clock(clock, new FixedTimeProvider(after)));
        var russian = new DateComponent { Format = "d MMMM yyyy", Culture = "ru-RU" };
        var ukrainian = new DateComponent { Format = "d MMMM yyyy", Culture = "uk-UA" };
        Assert.Equal("24 августа 2026", WidgetFormatter.Date(russian, before)); Assert.Equal("25 августа 2026", WidgetFormatter.Date(russian, after));
        Assert.Equal("24 серпня 2026", WidgetFormatter.Date(ukrainian, before));
        Assert.Equal("23:59", WidgetFormatter.Clock(new ClockComponent { Format = "'" }, before));
        Assert.Equal("2026-08-24", WidgetFormatter.Date(new DateComponent { Format = "yyyy-MM-dd", Culture = "not-a-culture" }, before));
    }

    [Fact]
    public void AllWidgetSettingsRoundTripWithImagesIdsTransformsAndOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var imagePath = Path.Combine(root, "pixel.bmp"); File.WriteAllBytes(imagePath, MinimalBmp());
            var archive = new ProjectArchive(); var project = archive.CreateProject("Widgets"); var editor = new SceneEditor(project.Scene);
            var image = editor.AddImage(archive.ImportAsset(project, imagePath), "Background", new(1, 1));
            var text = editor.AddText(); text.Transform.Position = new(12, 34); text.GetComponent<TextComponent>()!.Content = "Hello\nWorld"; text.GetComponent<TextComponent>()!.FontFamily = "Arial"; text.GetComponent<TextComponent>()!.FontSize = 27; text.GetComponent<TextComponent>()!.Color = new(10, 20, 30, 40); text.GetComponent<TextComponent>()!.Alignment = TextAlignment.Left;
            var clock = editor.AddClock(); clock.GetComponent<ClockComponent>()!.Format = "HH:mm:ss";
            var date = editor.AddDate(); date.GetComponent<DateComponent>()!.Format = "dd.MM.yyyy"; date.GetComponent<DateComponent>()!.Culture = "uk-UA";
            var path = Path.Combine(root, "widgets.mwp"); archive.Save(project, path);
            using var loaded = archive.Load(path); var objects = loaded.Project.Scene.Objects;
            Assert.Equal(WallpaperProject.CurrentVersion, loaded.Project.Version); Assert.Equal(new[] { image.Id, text.Id, clock.Id, date.Id }, objects.Select(x => x.Id));
            Assert.Equal(new Vector2(12, 34), objects[1].Transform.Position); Assert.Equal("Hello\nWorld", objects[1].GetComponent<TextComponent>()!.Content); Assert.Equal("Arial", objects[1].GetComponent<TextComponent>()!.FontFamily); Assert.Equal(new RgbaColor(10, 20, 30, 40), objects[1].GetComponent<TextComponent>()!.Color);
            Assert.Equal("HH:mm:ss", objects[2].GetComponent<ClockComponent>()!.Format); Assert.Equal("uk-UA", objects[3].GetComponent<DateComponent>()!.Culture);
            Assert.NotNull(objects[0].GetComponent<ImageComponent>());
        }
        finally { Directory.Delete(root, true); }
    }

    private static byte[] MinimalBmp() =>
    [0x42,0x4D,58,0,0,0,0,0,0,0,54,0,0,0,40,0,0,0,1,0,0,0,1,0,0,0,1,0,24,0,0,0,0,0,4,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,255,0];
    private sealed record FixedTimeProvider(DateTime LocalNow) : ITimeProvider;
}
