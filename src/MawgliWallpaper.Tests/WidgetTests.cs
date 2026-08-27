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
    [InlineData("Top",VerticalTextAlignment.Top,Vortice.DirectWrite.ParagraphAlignment.Near,0)]
    [InlineData("Center",VerticalTextAlignment.Center,Vortice.DirectWrite.ParagraphAlignment.Center,40)]
    [InlineData("Bottom",VerticalTextAlignment.Bottom,Vortice.DirectWrite.ParagraphAlignment.Far,80)]
    public void VerticalAlignmentMapsExplicitlyAndUsesRealBounds(string inspectorValue,VerticalTextAlignment expected,Vortice.DirectWrite.ParagraphAlignment rendered,float offset)
    {
        Assert.True(WidgetFormatter.TryParseVerticalAlignment(inspectorValue,out var model)); Assert.Equal(expected,model); Assert.Equal(rendered,TextAlignmentMapping.ToDirectWrite(model)); Assert.Equal(offset,WidgetFormatter.VerticalOffset(100,20,model));
    }

    [Theory]
    [InlineData(TextAlignment.Left,0)]
    [InlineData(TextAlignment.Center,40)]
    [InlineData(TextAlignment.Right,80)]
    public void HorizontalAlignmentUsesBoundsWithoutChangingObjectPosition(TextAlignment alignment,float offset)
    {
        var item=new SceneEditor(new Scene()).AddClock(); item.Transform.Position=new(123,456); item.Alignment(alignment); Assert.Equal(offset,WidgetFormatter.HorizontalOffset(100,20,alignment)); Assert.Equal(new Vector2(123,456),item.Transform.Position);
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
    public void TextClockAndDatePropertyChangesAreSingleUndoOperations()
    {
        var editor=new SceneEditor(new Scene()); var text=editor.AddText(); var clock=editor.AddClock(); var date=editor.AddDate();
        Assert.True(editor.UpdateComponent<TextComponent>(text.Id,value=>{ value.Content="Changed"; value.Style=new TextStyle { FontFamily="Arial",FontSize=44,Color=new(1,2,3,4),Alignment=TextAlignment.Right,VerticalAlignment=VerticalTextAlignment.Bottom,Bold=true,Italic=true,Underline=true }; })); Assert.True(editor.Undo()); Assert.Equal("Hello World",editor.Scene.Objects.Single(item=>item.Id==text.Id).GetComponent<TextComponent>()!.Content); Assert.True(editor.Redo()); Assert.Equal("Changed",editor.Scene.Objects.Single(item=>item.Id==text.Id).GetComponent<TextComponent>()!.Content);
        Assert.True(editor.UpdateComponent<ClockComponent>(clock.Id,value=>{ value.Format="hh:mm:ss tt"; value.Use24Hour=false; value.ShowSeconds=true; value.Style.Alignment=TextAlignment.Left; })); Assert.True(editor.Undo()); Assert.Equal("HH:mm",editor.Scene.Objects.Single(item=>item.Id==clock.Id).GetComponent<ClockComponent>()!.Format); Assert.True(editor.Redo()); Assert.False(editor.Scene.Objects.Single(item=>item.Id==clock.Id).GetComponent<ClockComponent>()!.Use24Hour);
        Assert.True(editor.UpdateComponent<DateComponent>(date.Id,value=>{ value.Format="dd MMMM, yyyy"; value.Culture="uk-UA"; value.Style.VerticalAlignment=VerticalTextAlignment.Top; })); Assert.True(editor.Undo()); Assert.Equal(string.Empty,editor.Scene.Objects.Single(item=>item.Id==date.Id).GetComponent<DateComponent>()!.Culture); Assert.True(editor.Redo()); Assert.Equal("uk-UA",editor.Scene.Objects.Single(item=>item.Id==date.Id).GetComponent<DateComponent>()!.Culture);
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
        Assert.Equal("HH:mm",WidgetFormatter.StandardClockFormat(true,false)); Assert.Equal("HH:mm:ss",WidgetFormatter.StandardClockFormat(true,true)); Assert.Equal("hh:mm tt",WidgetFormatter.StandardClockFormat(false,false)); Assert.Equal("hh:mm:ss tt",WidgetFormatter.StandardClockFormat(false,true));
        Assert.Equal("11:59 PM",WidgetFormatter.Clock(new ClockComponent { Format="hh:mm tt",Use24Hour=false },before)); Assert.Equal("23:59:59",WidgetFormatter.Clock(new ClockComponent { Format="HH:mm:ss",ShowSeconds=true },before));
        Assert.Equal("24 August 2026",WidgetFormatter.Date(new DateComponent { Format="dd MMMM yyyy",Culture="en-US" },before)); Assert.Equal("24 серпня, 2026",WidgetFormatter.Date(new DateComponent { Format="dd MMMM, yyyy",Culture="uk-UA" },before));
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
            var text = editor.AddText(); text.Transform.Position = new(12, 34); text.GetComponent<TextComponent>()!.Content = "Hello\nWorld"; text.GetComponent<TextComponent>()!.FontFamily = "Missing Font Name"; text.GetComponent<TextComponent>()!.FontSize = 27; text.GetComponent<TextComponent>()!.Color = new(10, 20, 30, 40); text.GetComponent<TextComponent>()!.Alignment = TextAlignment.Left; text.GetComponent<TextComponent>()!.VerticalAlignment=VerticalTextAlignment.Bottom; text.GetComponent<TextComponent>()!.Style.Bold=true; text.GetComponent<TextComponent>()!.Style.Italic=true; text.GetComponent<TextComponent>()!.Style.Underline=true;
            var clock = editor.AddClock(); clock.GetComponent<ClockComponent>()!.Format = "hh:mm:ss tt"; clock.GetComponent<ClockComponent>()!.Use24Hour=false; clock.GetComponent<ClockComponent>()!.ShowSeconds=true;
            var date = editor.AddDate(); date.GetComponent<DateComponent>()!.Format = "dd MMMM, yyyy"; date.GetComponent<DateComponent>()!.Culture = "uk-UA"; date.GetComponent<DateComponent>()!.VerticalAlignment=VerticalTextAlignment.Top;
            var path = Path.Combine(root, "widgets.mwp"); archive.Save(project, path);
            using var loaded = archive.Load(path); var objects = loaded.Project.Scene.Objects;
            Assert.Equal(WallpaperProject.CurrentVersion, loaded.Project.Version); Assert.Equal(new[] { image.Id, text.Id, clock.Id, date.Id }, objects.Select(x => x.Id));
            Assert.Equal(new Vector2(12, 34), objects[1].Transform.Position); Assert.Equal("Hello\nWorld", objects[1].GetComponent<TextComponent>()!.Content); Assert.Equal("Missing Font Name", objects[1].GetComponent<TextComponent>()!.FontFamily); Assert.Equal(new RgbaColor(10, 20, 30, 40), objects[1].GetComponent<TextComponent>()!.Color); Assert.Equal(VerticalTextAlignment.Bottom,objects[1].GetComponent<TextComponent>()!.VerticalAlignment); Assert.True(objects[1].GetComponent<TextComponent>()!.Style.Bold && objects[1].GetComponent<TextComponent>()!.Style.Italic && objects[1].GetComponent<TextComponent>()!.Style.Underline);
            Assert.Equal("hh:mm:ss tt", objects[2].GetComponent<ClockComponent>()!.Format); Assert.False(objects[2].GetComponent<ClockComponent>()!.Use24Hour); Assert.True(objects[2].GetComponent<ClockComponent>()!.ShowSeconds); Assert.Equal("uk-UA", objects[3].GetComponent<DateComponent>()!.Culture); Assert.Equal(VerticalTextAlignment.Top,objects[3].GetComponent<DateComponent>()!.VerticalAlignment);
            Assert.NotNull(objects[0].GetComponent<ImageComponent>());
        }
        finally { Directory.Delete(root, true); }
    }

    private static byte[] MinimalBmp() =>
    [0x42,0x4D,58,0,0,0,0,0,0,0,54,0,0,0,40,0,0,0,1,0,0,0,1,0,0,0,1,0,24,0,0,0,0,0,4,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,255,0];
    private sealed record FixedTimeProvider(DateTime LocalNow) : ITimeProvider;
}

file static class WidgetTestExtensions
{
    public static void Alignment(this GameObject item,TextAlignment alignment) => item.GetComponent<ClockComponent>()!.Alignment=alignment;
}
