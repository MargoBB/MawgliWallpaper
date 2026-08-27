using System.IO.Compression;
using System.Text.Json;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class AnimationTests
{
    [Theory]
    [InlineData(-1, 100)]
    [InlineData(0, 100)]
    [InlineData(.5, 225)]
    [InlineData(1, 350)]
    [InlineData(2, 600)]
    [InlineData(3, 600)]
    public void LinearEvaluationHandlesBeforeExactBetweenAndAfterKeyframes(double time, double expected)
    {
        var track = Track(AnimationProperty.PositionX, Guid.NewGuid(), (0,100), (2,600));
        Assert.Equal(expected, AnimationEvaluator.EvaluateTrack(track,time), 6);
    }

    [Theory]
    [InlineData(0,0,1,0,1)]
    [InlineData(.5,50,1.1666667,15,.8333333)]
    [InlineData(1,100,1.3333333,30,.6666667)]
    [InlineData(1.5,150,1.5,45,.5)]
    [InlineData(2,200,1.6666667,60,.3333333)]
    [InlineData(2.5,250,1.8333333,75,.1666667)]
    [InlineData(3,300,2,90,0)]
    public void ExactTimelineSeekInterpolatesInsteadOfJumpingToNearestKey(double time,double position,double scale,double rotation,double opacity)
    {
        var item=new GameObject(); var clip=new AnimationClip { Duration=3,Tracks=[Track(AnimationProperty.PositionX,item.Id,(0,0),(3,300)),Track(AnimationProperty.PositionY,item.Id,(0,0),(3,300)),Track(AnimationProperty.ScaleX,item.Id,(0,1),(3,2)),Track(AnimationProperty.ScaleY,item.Id,(0,1),(3,2)),Track(AnimationProperty.Rotation,item.Id,(0,0),(3,90)),Track(AnimationProperty.Opacity,item.Id,(0,1),(3,0))] };
        var value=AnimationEvaluator.EvaluateTransform(clip,time,item); Assert.Equal(position,value.Position.X,4); Assert.Equal(position,value.Position.Y,4); Assert.Equal(scale,value.Scale.X,4); Assert.Equal(scale,value.Scale.Y,4); Assert.Equal(rotation,value.Rotation,4); Assert.Equal(opacity,value.Opacity,4);
    }

    [Fact]
    public void AllSupportedPreviewPropertiesInterpolateTogetherAndUntrackedValuesStayAtBase()
    {
        var item=new GameObject(); item.Transform.Position=new(10,20); item.Transform.Scale=new(1,1); item.Transform.Rotation=0; item.Transform.Opacity=1; item.Transform.Size=new(321,123);
        var clip=new AnimationClip { Duration=2, Tracks=[
            Track(AnimationProperty.PositionX,item.Id,(0,100),(2,600)), Track(AnimationProperty.PositionY,item.Id,(0,100),(2,300)),
            Track(AnimationProperty.ScaleX,item.Id,(0,1),(2,2)), Track(AnimationProperty.ScaleY,item.Id,(0,1),(2,3)),
            Track(AnimationProperty.Rotation,item.Id,(0,0),(2,90)), Track(AnimationProperty.Opacity,item.Id,(0,1),(2,.2))] };
        var value=AnimationEvaluator.EvaluateTransform(clip,1,item);
        Assert.Equal(new Vector2(350,200),value.Position); Assert.Equal(new Vector2(1.5f,2),value.Scale); Assert.Equal(45,value.Rotation); Assert.Equal(.6f,value.Opacity,5); Assert.Equal(new Vector2(321,123),value.Size);
    }

    [Theory]
    [InlineData(AnimationProperty.PositionX, 350)]
    [InlineData(AnimationProperty.PositionY, 350)]
    [InlineData(AnimationProperty.ScaleX, 1.5)]
    [InlineData(AnimationProperty.ScaleY, 1.5)]
    [InlineData(AnimationProperty.Rotation, 45)]
    [InlineData(AnimationProperty.Opacity, .5)]
    public void EverySupportedTrackIndependentlyChangesItsTransformProperty(AnimationProperty property, double expected)
    {
        var item=new GameObject(); var start=property is AnimationProperty.ScaleX or AnimationProperty.ScaleY or AnimationProperty.Opacity ? 1 : property is AnimationProperty.PositionX or AnimationProperty.PositionY ? 100 : 0; var end=property switch { AnimationProperty.PositionX or AnimationProperty.PositionY=>600, AnimationProperty.ScaleX or AnimationProperty.ScaleY=>2, AnimationProperty.Rotation=>90, _=>0 };
        var value=AnimationEvaluator.EvaluateTransform(new AnimationClip { Duration=2, Tracks=[Track(property,item.Id,(0,start),(2,end))] },1,item);
        var actual=property switch { AnimationProperty.PositionX=>value.Position.X, AnimationProperty.PositionY=>value.Position.Y, AnimationProperty.ScaleX=>value.Scale.X, AnimationProperty.ScaleY=>value.Scale.Y, AnimationProperty.Rotation=>value.Rotation, _=>value.Opacity };
        Assert.Equal(expected,actual,5);
    }

    [Fact]
    public void CombinedTransformMatchesExpectedMidpoint()
    {
        var item=new GameObject(); var clip=new AnimationClip { Duration=2, Tracks=[Track(AnimationProperty.PositionX,item.Id,(0,100),(2,600)),Track(AnimationProperty.PositionY,item.Id,(0,100),(2,500)),Track(AnimationProperty.ScaleX,item.Id,(0,1),(2,2)),Track(AnimationProperty.ScaleY,item.Id,(0,1),(2,.5)),Track(AnimationProperty.Rotation,item.Id,(0,0),(2,90)),Track(AnimationProperty.Opacity,item.Id,(0,1),(2,.2))] };
        var value=AnimationEvaluator.EvaluateTransform(clip,1,item); Assert.Equal(new Vector2(350,300),value.Position); Assert.Equal(new Vector2(1.5f,.75f),value.Scale); Assert.Equal(45,value.Rotation); Assert.Equal(.6f,value.Opacity,5);
    }

    [Fact]
    public void CompoundPositionAndScaleTracksInterpolateBothCoordinates()
    {
        var item=new GameObject(); var position=new AnimationTrack { TargetObjectId=item.Id,Property=AnimationProperty.Position,Keyframes=[new Keyframe { Time=0,Value=100,ValueY=100 },new Keyframe { Time=2,Value=600,ValueY=500 }] }; var scale=new AnimationTrack { TargetObjectId=item.Id,Property=AnimationProperty.Scale,Keyframes=[new Keyframe { Time=0,Value=1,ValueY=1 },new Keyframe { Time=2,Value=2,ValueY=.5 }] };
        var clip=new AnimationClip { Duration=2,Tracks=[position,scale] }; var midpoint=AnimationEvaluator.EvaluateTransform(clip,1,item); Assert.Equal(new Vector2(350,300),midpoint.Position); Assert.Equal(new Vector2(1.5f,.75f),midpoint.Scale);
    }

    [Fact]
    public void LegacySeparateAxisTracksRemainBackwardCompatible()
    {
        var item=new GameObject(); var clip=new AnimationClip { Duration=2,Tracks=[Track(AnimationProperty.PositionX,item.Id,(0,100),(2,600)),Track(AnimationProperty.PositionY,item.Id,(0,100),(2,500)),Track(AnimationProperty.ScaleX,item.Id,(0,1),(2,2)),Track(AnimationProperty.ScaleY,item.Id,(0,1),(2,.5))] };
        var midpoint=AnimationEvaluator.EvaluateTransform(clip,1,item); Assert.Equal(new Vector2(350,300),midpoint.Position); Assert.Equal(new Vector2(1.5f,.75f),midpoint.Scale);
    }

    [Fact]
    public void CompoundTracksSaveLoadAndEvaluateBothCoordinates()
    {
        var archive=new ProjectArchive(); var project=archive.CreateProject("Compound"); var item=new GameObject(); var clip=new AnimationClip { Duration=2,Tracks=[new AnimationTrack { TargetObjectId=item.Id,Property=AnimationProperty.Position,Keyframes=[new Keyframe { Time=0,Value=100,ValueY=100 },new Keyframe { Time=2,Value=600,ValueY=500 }] },new AnimationTrack { TargetObjectId=item.Id,Property=AnimationProperty.Scale,Keyframes=[new Keyframe { Time=0,Value=1,ValueY=1 },new Keyframe { Time=2,Value=2,ValueY=.5 }] }] }; item.Components.Add(new AnimationComponent { ActiveClipId=clip.Id,Clips=[clip] }); project.Scene.Objects.Add(item); var path=Path.Combine(Path.GetTempPath(),$"mawgli-compound-{Guid.NewGuid():N}.mwp");
        try { archive.Save(project,path); using var loaded=archive.Load(path); var restoredItem=loaded.Project.Scene.Objects.Single(); var restored=restoredItem.GetComponent<AnimationComponent>()!.Clips.Single(); var midpoint=AnimationEvaluator.EvaluateTransform(restored,1,restoredItem); Assert.Equal(new Vector2(350,300),midpoint.Position); Assert.Equal(new Vector2(1.5f,.75f),midpoint.Scale); Assert.All(restored.Tracks.SelectMany(track=>track.Keyframes),key=>Assert.NotNull(key.ValueY)); } finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void DeletedAnimationDataDoesNotReturnAfterSaveLoad()
    {
        var archive=new ProjectArchive(); var project=archive.CreateProject("Deleted"); var item=new GameObject(); item.Transform.Position=new(25,40); var clip=new AnimationClip { Duration=2,Tracks=[] }; item.Components.Add(new AnimationComponent { ActiveClipId=clip.Id,Clips=[clip] }); project.Scene.Objects.Add(item); var path=Path.Combine(Path.GetTempPath(),$"mawgli-deleted-{Guid.NewGuid():N}.mwp");
        try { archive.Save(project,path); using var loaded=archive.Load(path); var restored=loaded.Project.Scene.Objects.Single(); var restoredClip=restored.GetComponent<AnimationComponent>()!.Clips.Single(); Assert.Empty(restoredClip.Tracks); Assert.Equal(new Vector2(25,40),AnimationEvaluator.EvaluateTransform(restoredClip,1,restored).Position); } finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void KeyframeStoresTimeValueAndInterpolation()
    {
        var key = new Keyframe { Time = 1.25, Value = 42.5, Interpolation = InterpolationMode.Step };
        Assert.Equal(1.25, key.Time); Assert.Equal(42.5, key.Value); Assert.Equal(InterpolationMode.Step, key.Interpolation);
    }

    [Fact]
    public void StepAndLinearInterpolationHandleBeforeFirstAndAfterLast()
    {
        var step = Track(InterpolationMode.Step, (0, 0), (2, 100)); var linear = Track(InterpolationMode.Linear, (1, 0), (3, 100));
        Assert.Equal(0, AnimationEvaluator.EvaluateTrack(step, 1)); Assert.Equal(50, AnimationEvaluator.EvaluateTrack(linear, 2));
        Assert.Equal(0, AnimationEvaluator.EvaluateTrack(linear, 0)); Assert.Equal(100, AnimationEvaluator.EvaluateTrack(linear, 7)); Assert.Equal(100, AnimationEvaluator.EvaluateTrack(linear, 3));
    }

    [Fact]
    public void EvaluatorCalculatesMultipleTracksAtOneTimeWithoutChangingBaseTransform()
    {
        var item = new GameObject(); item.Transform.Position = new(10, 20); item.Transform.Rotation = 30; item.Transform.Opacity = .9f;
        var clip = new AnimationClip { Duration = 2, Tracks = [Track(AnimationProperty.PositionX, item.Id, (0, 0), (2, 100)), Track(AnimationProperty.Rotation, item.Id, (0, 0), (2, 180)), Track(AnimationProperty.Opacity, item.Id, (0, 1), (2, .5))] };
        var values = AnimationEvaluator.Evaluate(clip, 1); Assert.Equal([50, 90, .75], values.Select(x => x.Value));
        var effective = AnimationEvaluator.EvaluateTransform(clip, 1, item); Assert.Equal(new Vector2(50, 20), effective.Position); Assert.Equal(90, effective.Rotation); Assert.Equal(.75f, effective.Opacity);
        Assert.Equal(new Vector2(10, 20), item.Transform.Position); Assert.Equal(30, item.Transform.Rotation); Assert.Equal(.9f, item.Transform.Opacity);
    }

    [Fact]
    public void TracksCanTargetMultipleObjectsIndependently()
    {
        var first = new GameObject(); var second = new GameObject(); var clip = new AnimationClip { Duration = 1, Tracks = [Track(AnimationProperty.PositionX, first.Id, (0, 0), (1, 10)), Track(AnimationProperty.PositionX, second.Id, (0, 100), (1, 200))] };
        Assert.Equal(5, AnimationEvaluator.EvaluateTransform(clip, .5, first).Position.X); Assert.Equal(150, AnimationEvaluator.EvaluateTransform(clip, .5, second).Position.X);
    }

    [Fact]
    public void PlayerSupportsPlayPauseStopAndSeekUsingDeltaTime()
    {
        var player = new AnimationPlayer(new AnimationClip { Duration = 5 }); player.Seek(2.5); Assert.Equal(2.5, player.CurrentTime); Assert.False(player.IsPlaying);
        player.Play(); player.Update(.75); Assert.Equal(3.25, player.CurrentTime); player.Pause(); player.Update(1); Assert.Equal(3.25, player.CurrentTime);
        player.Stop(); Assert.False(player.IsPlaying); Assert.Equal(0, player.CurrentTime); var item = new GameObject(); item.Transform.Rotation = 33; Assert.Equal(33, player.Evaluate(item).Rotation);
    }

    [Fact]
    public void StopThenSeekToClipStartEvaluatesFirstKeysWithoutMutatingBaseOrAnimation()
    {
        var item=new GameObject(); item.Transform.Position=new(25,35); item.Transform.Scale=new(1,1); item.Transform.Rotation=10; item.Transform.Opacity=.9f; var baseJson=JsonSerializer.Serialize(item.Transform);
        var clip=new AnimationClip { Duration=3,Tracks=[Track(AnimationProperty.PositionX,item.Id,(0,100),(3,800)),Track(AnimationProperty.PositionY,item.Id,(0,200),(3,900)),Track(AnimationProperty.ScaleX,item.Id,(0,1),(3,2)),Track(AnimationProperty.ScaleY,item.Id,(0,1),(3,.5)),Track(AnimationProperty.Rotation,item.Id,(0,0),(3,90)),Track(AnimationProperty.Opacity,item.Id,(0,1),(3,.2))] }; var clipJson=JsonSerializer.Serialize(clip); var player=new AnimationPlayer(clip);
        player.Play(); player.Update(3); Assert.Equal(3,player.CurrentTime); player.Stop(); player.Seek(0); var stopped=player.Evaluate(item);
        Assert.Equal(0,player.CurrentTime); Assert.Equal(new Vector2(100,200),stopped.Position); Assert.Equal(new Vector2(1,1),stopped.Scale); Assert.Equal(0,stopped.Rotation); Assert.Equal(1,stopped.Opacity); Assert.Equal(baseJson,JsonSerializer.Serialize(item.Transform)); Assert.Equal(clipJson,JsonSerializer.Serialize(clip));
        player.Play(); player.Update(1.5); player.Stop(); player.Seek(0); Assert.Equal(100,player.Evaluate(item).Position.X); player.Seek(2); player.Stop(); player.Seek(0); Assert.Equal(100,player.Evaluate(item).Position.X);
    }

    [Fact]
    public void PlayerLoopsOrStopsAtClipDuration()
    {
        var loop = new AnimationPlayer(new AnimationClip { Duration = 5, Loop = true }); loop.Play(); loop.Update(5.5); Assert.True(loop.IsPlaying); Assert.Equal(.5, loop.CurrentTime, 6);
        var once = new AnimationPlayer(new AnimationClip { Duration = 5 }); once.Play(); once.Update(7); Assert.False(once.IsPlaying); Assert.Equal(5, once.CurrentTime);
    }

    [Fact]
    public void ClipSwitchPreservesGlobalPreviewTimeAndPlaybackWhileSetClipResetsForProjectOpen()
    {
        var first=new AnimationClip { Duration=3 }; var second=new AnimationClip { Duration=4 }; var player=new AnimationPlayer(first); Assert.Equal(0,player.CurrentTime); Assert.False(player.IsPlaying); player.Seek(1.5); player.Play(); player.SwitchClip(second); Assert.Equal(1.5,player.CurrentTime); Assert.True(player.IsPlaying); player.Pause(); Assert.Equal(1.5,player.CurrentTime); player.SetClip(first); Assert.Equal(0,player.CurrentTime); Assert.False(player.IsPlaying);
    }

    [Fact]
    public void AnimationComponentSerializesCompletelyInsideMwp()
    {
        var archive = new ProjectArchive(); var project = archive.CreateProject("Animated"); var item = new GameObject { Name = "Moon" }; var clip = new AnimationClip { Name = "Float", Duration = 4, Loop = true, Tracks = [Track(AnimationProperty.PositionY, item.Id, (0, 10), (2, 40), (4, 10))] }; item.Components.Add(new AnimationComponent { ActiveClipId = clip.Id, Clips = [clip] }); project.Scene.Objects.Add(item);
        var path = Path.Combine(Path.GetTempPath(), $"mawgli-animation-{Guid.NewGuid():N}.mwp"); try { archive.Save(project, path); using var loaded = archive.Load(path); var loadedItem=loaded.Project.Scene.Objects.Single(); var component = loadedItem.GetComponent<AnimationComponent>()!; var restored = Assert.Single(component.Clips); Assert.Equal(clip.Id, component.ActiveClipId); Assert.Equal("Float", restored.Name); Assert.Equal(4, restored.Duration); Assert.True(restored.Loop); Assert.Equal(AnimationProperty.PositionY, Assert.Single(restored.Tracks).Property); Assert.Equal(3, restored.Tracks[0].Keyframes.Count); Assert.Equal(InterpolationMode.Linear, restored.Tracks[0].Keyframes[1].Interpolation); Assert.Equal(25,AnimationEvaluator.EvaluateTransform(restored,1,loadedItem).Position.Y); } finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void VersionThreeProjectMigratesToFourWithoutAnimationsOrSceneChanges()
    {
        var project = new WallpaperProject { Version = 3, Name = "Stage 3C" }; project.Scene.Objects.Add(new GameObject { Name = "Existing" }); var path = Path.Combine(Path.GetTempPath(), $"mawgli-v3-{Guid.NewGuid():N}.mwp");
        try { using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) { var entry = zip.CreateEntry("project.json"); using var stream = entry.Open(); JsonSerializer.Serialize(stream, project, new JsonSerializerOptions(JsonSerializerDefaults.Web)); } using var loaded = new ProjectArchive().Load(path); Assert.Equal(4, loaded.Project.Version); var item = Assert.Single(loaded.Project.Scene.Objects); Assert.Equal("Existing", item.Name); Assert.Null(item.GetComponent<AnimationComponent>()); } finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void SceneEditorCloneAndUndoPreserveAnimationComponent()
    {
        var scene = new Scene(); var editor = new SceneEditor(scene); var item = editor.AddText(); var clip = new AnimationClip { Name = "Pulse", Duration = 1, Tracks = [Track(AnimationProperty.Opacity, item.Id, (0, 1), (1, 0))] }; item.Components.Add(new AnimationComponent { ActiveClipId = clip.Id, Clips = [clip] }); var copy = editor.Duplicate(item.Id)!;
        var copiedClip = copy.GetComponent<AnimationComponent>()!.Clips.Single(); Assert.NotSame(clip, copiedClip); Assert.Equal(copy.Id, copiedClip.Tracks.Single().TargetObjectId); Assert.True(editor.Undo()); Assert.NotNull(scene.Objects.Single().GetComponent<AnimationComponent>()); Assert.True(editor.Redo()); Assert.Equal(2, scene.Objects.Count);
    }

    private static AnimationTrack Track(InterpolationMode mode, params (double Time, double Value)[] keys) { var track = Track(AnimationProperty.Rotation, Guid.Empty, keys); foreach (var key in track.Keyframes) key.Interpolation = mode; return track; }
    private static AnimationTrack Track(AnimationProperty property, Guid target, params (double Time, double Value)[] keys) => new() { TargetObjectId = target, Property = property, Keyframes = keys.Select(x => new Keyframe { Time = x.Time, Value = x.Value, Interpolation = InterpolationMode.Linear }).ToList() };
}
