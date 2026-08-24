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
            Assert.Equal(new Vector2(140, 70), item.Transform.Size); Assert.Equal(new Vector2(10, 20), item.Transform.Position);
            tool.Begin(item, TransformOperation.Rotate, new(75, 0)); tool.Update(new(150, 55)); tool.End();
            Assert.NotEqual(0, item.Transform.Rotation);
        }
    }

    [Fact]
    public void ProportionalResizePreservesAspectRatioAndOppositeCorner()
    {
        var item = Item(new(0, 0), new(800, 600)); var tool = new TransformTool(); tool.Begin(item, TransformOperation.BottomRight, new(800, 600)); tool.Update(new(1000, 600)); tool.End();
        Assert.Equal(1000, item.Transform.Size.X, 3); Assert.Equal(750, item.Transform.Size.Y, 3); Assert.Equal(800f / 600, item.Transform.Size.X / item.Transform.Size.Y, 3); Assert.Equal(Vector2.Zero, item.Transform.Position);
    }

    [Fact]
    public void ProportionalResizeFollowsSmallMouseDeltasMonotonicallyWithoutAxisSwitching()
    {
        var item = Item(Vector2.Zero, new(800, 600)); var tool = new TransformTool(); tool.Begin(item, TransformOperation.BottomRight, new(800, 600));
        for (var delta = 0; delta <= 5; delta++) { tool.Update(new(800 + delta, 600 + (delta == 3 ? 40 : 0))); Assert.Equal(800 + delta, item.Transform.Size.X, 3); Assert.Equal((800 + delta) / (800f / 600), item.Transform.Size.Y, 3); }
        tool.Update(new(805.25f, 600)); Assert.Equal(805.25f, item.Transform.Size.X, 3); tool.End();
    }

    [Fact]
    public void ResizeStopsAtMinimumWithoutFlippingAndRecoversFromInitialState()
    {
        var item = Item(Vector2.Zero, new(100, 100)); var tool = new TransformTool(); tool.Begin(item, TransformOperation.BottomRight, new(100, 100)); float previous = 100;
        foreach (var delta in new[] { 0f, -10, -20, -30, -40, -50, -60, -70, -80, -90, -99, -120, -200 })
        {
            tool.Update(new(100 + delta, 100)); Assert.True(item.Transform.Size.X <= previous); Assert.True(item.Transform.Size.X >= TransformTool.MinimumSize); Assert.True(item.Transform.Size.Y >= TransformTool.MinimumSize); previous = item.Transform.Size.X;
        }
        tool.Update(new(10, 100)); Assert.Equal(10, item.Transform.Size.X, 3); Assert.Equal(10, item.Transform.Size.Y, 3); tool.End();
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(45f)]
    [InlineData(90f)]
    [InlineData(135f)]
    public void ProportionalResizeUsesObjectLocalCoordinatesAtEveryRequiredRotation(float rotation)
    {
        var item = Item(new(100, 100), new(800, 600)); item.Transform.Rotation = rotation; var fixedBefore = WorldCorner(item.Transform, -1, -1); var pointer = WorldCorner(item.Transform, 1, 1); var worldDelta = RotateVector(new(-200, -150), rotation); var tool = new TransformTool();
        tool.Begin(item, TransformOperation.BottomRight, pointer); tool.Update(new(pointer.X + worldDelta.X, pointer.Y + worldDelta.Y)); tool.End();
        Assert.Equal(600, item.Transform.Size.X, 2); Assert.Equal(450, item.Transform.Size.Y, 2); Assert.Equal(800f / 600, item.Transform.Size.X / item.Transform.Size.Y, 3); var fixedAfter = WorldCorner(item.Transform, -1, -1); Assert.Equal(fixedBefore.X, fixedAfter.X, 2); Assert.Equal(fixedBefore.Y, fixedAfter.Y, 2);
    }

    [Fact]
    public void AltResizeKeepsCenterAndControlAllowsFreeResize()
    {
        var item = Item(new(100, 100), new(800, 600)); var center = Center(item.Transform); var tool = new TransformTool();
        tool.Begin(item, TransformOperation.BottomRight, new(900, 700)); tool.Update(new(1000, 775), TransformModifiers.Alt); tool.End(); Assert.Equal(center, Center(item.Transform)); Assert.Equal(1000, item.Transform.Size.X, 3); Assert.Equal(750, item.Transform.Size.Y, 3);
        item = Item(new(100, 100), new(800, 600)); tool.Begin(item, TransformOperation.BottomRight, new(900, 700)); tool.Update(new(1100, 700), TransformModifiers.Control); tool.End(); Assert.Equal(new Vector2(1000, 600), item.Transform.Size); Assert.Equal(new Vector2(100, 100), item.Transform.Position);
    }

    [Fact]
    public void AltControlResizesOppositeCornersAroundCenterAndModifiersAreLive()
    {
        var item = Item(new(100, 100), new(800, 600)); var center = Center(item.Transform); var tool = new TransformTool(); tool.Begin(item, TransformOperation.BottomRight, new(900, 700));
        tool.Update(new(1000, 750), TransformModifiers.Alt | TransformModifiers.Control); Assert.Equal(center, Center(item.Transform)); Assert.Equal(new Vector2(1000, 700), item.Transform.Size);
        tool.Update(new(1000, 750), TransformModifiers.None); tool.End(); Assert.Equal(new Vector2(100, 100), item.Transform.Position); Assert.Equal(800f / 600, item.Transform.Size.X / item.Transform.Size.Y, 3);
    }

    [Fact]
    public void RotatedResizeKeepsOppositeCornerInObjectLocalCoordinates()
    {
        var item = Item(new(100, 100), new(200, 100)); item.Transform.Rotation = 30; var fixedBefore = WorldCorner(item.Transform, -1, -1); var dragged = WorldCorner(item.Transform, 1, 1); var tool = new TransformTool();
        tool.Begin(item, TransformOperation.BottomRight, dragged); tool.Update(new(dragged.X + 80, dragged.Y + 40), TransformModifiers.Control); tool.End(); var fixedAfter = WorldCorner(item.Transform, -1, -1);
        Assert.Equal(fixedBefore.X, fixedAfter.X, 3); Assert.Equal(fixedBefore.Y, fixedAfter.Y, 3); Assert.True(item.Transform.Size.X >= TransformTool.MinimumSize); Assert.True(item.Transform.Size.Y >= TransformTool.MinimumSize);
    }

    [Fact]
    public void RotationSnapUsesHysteresisForJitterSequence()
    {
        var inputs = new[] { 89f, 89.5f, 90.2f, 89.7f, 90.4f, 89.8f, 91f, 94f, 97f, 99f };
        var outputs = new[] { 90f, 90f, 90f, 90f, 90f, 90f, 90f, 90f, 90f, 99f };
        var snapped = new[] { true, true, true, true, true, true, true, true, true, false };
        var item = Item(Vector2.Zero, new(100, 100)); var tool = new TransformTool(); tool.Begin(item, TransformOperation.Rotate, PointAt(0));
        for (var index = 0; index < inputs.Length; index++) { tool.Update(PointAt(inputs[index])); Assert.Equal(outputs[index], item.Transform.Rotation, 2); Assert.Equal(snapped[index], tool.IsRotationSnapped); }
        tool.End();
    }

    [Fact]
    public void RotationSnapWorksInBothDirectionsAndAtEveryPrimaryAngle()
    {
        AssertRotation(89, 90, true); AssertRotation(93, 90, true); AssertRotation(80, 80, false);
        foreach (var target in new[] { 0f, 90f, 180f, 270f, 360f })
        {
            var item = Item(Vector2.Zero, new(100, 100)); item.Transform.Rotation = target; var tool = new TransformTool(); tool.Begin(item, TransformOperation.Rotate, PointAt(0)); tool.Update(PointAt(1));
            Assert.Equal(target, item.Transform.Rotation, 2); Assert.True(tool.IsRotationSnapped); Assert.Equal(target, tool.RotationSnapTarget); tool.End();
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
    private static GameObject Item(Vector2 position, Vector2 size) => new() { Transform = { Position = position, Size = size } };
    private static Vector2 Center(Transform transform) => new(transform.Position.X + transform.Size.X / 2, transform.Position.Y + transform.Size.Y / 2);
    private static Vector2 WorldCorner(Transform transform, float sx, float sy) { var center = Center(transform); var radians = transform.Rotation * MathF.PI / 180; var x = sx * transform.Size.X / 2; var y = sy * transform.Size.Y / 2; return new(center.X + x * MathF.Cos(radians) - y * MathF.Sin(radians), center.Y + x * MathF.Sin(radians) + y * MathF.Cos(radians)); }
    private static Vector2 RotateVector(Vector2 value, float degrees) { var radians = degrees * MathF.PI / 180; return new(value.X * MathF.Cos(radians) - value.Y * MathF.Sin(radians), value.X * MathF.Sin(radians) + value.Y * MathF.Cos(radians)); }
    private static Vector2 PointAt(float degrees) { var radians = degrees * MathF.PI / 180; return new(50 + 50 * MathF.Cos(radians), 50 + 50 * MathF.Sin(radians)); }
    private static void AssertRotation(float input, float expected, bool snapped) { var item = Item(Vector2.Zero, new(100, 100)); var tool = new TransformTool(); tool.Begin(item, TransformOperation.Rotate, PointAt(0)); tool.Update(PointAt(input)); Assert.Equal(expected, item.Transform.Rotation, 2); Assert.Equal(snapped, tool.IsRotationSnapped); tool.End(); }
}
