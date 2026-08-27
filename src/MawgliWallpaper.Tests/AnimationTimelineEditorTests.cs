using MawgliWallpaper.Core;
using MawgliWallpaper.Editor;

namespace MawgliWallpaper.Tests;

public sealed class AnimationTimelineEditorTests
{
    [Theory]
    [InlineData(-25,300,3,0)]
    [InlineData(0,300,3,0)]
    [InlineData(100,300,3,1)]
    [InlineData(150,300,3,1.5)]
    [InlineData(200,300,3,2)]
    [InlineData(300,300,3,3)]
    [InlineData(350,300,3,3)]
    public void TimelineCoordinateMapperUsesExactRulerCoordinateAndClamps(double rulerX,double rulerWidth,double duration,double expected)
        => Assert.Equal(expected,TimelineCoordinateMapper.ToTime(rulerX,duration,rulerWidth),8);

    [Fact]
    public void ClipLifecycleRenameDurationAndUndoRedoUseSceneHistory()
    {
        var (scene, history, timeline, item) = Create();
        var clip = timeline.CreateClip(item.Id)!;
        Assert.Equal(5, clip.Duration); Assert.True(history.CanUndo);
        Assert.True(timeline.RenameClip(item.Id, clip.Id, "Walk"));
        Assert.True(timeline.SetDuration(item.Id, clip.Id, 2.5));
        Assert.Equal("Walk", timeline.ActiveClip(item)!.Name); Assert.Equal(2.5, timeline.ActiveClip(item)!.Duration);
        Assert.True(history.Undo()); item=scene.Objects.Single(); Assert.Equal(5, timeline.ActiveClip(item)!.Duration);
        Assert.True(history.Undo()); item=scene.Objects.Single(); Assert.Equal("Animation", timeline.ActiveClip(item)!.Name);
        Assert.True(history.Redo()); item=scene.Objects.Single(); Assert.Equal("Walk", timeline.ActiveClip(item)!.Name);
        Assert.True(timeline.DeleteClip(item.Id, clip.Id)); Assert.Null(timeline.ActiveClip(item));
        Assert.True(history.Undo()); item=scene.Objects.Single(); Assert.Equal("Walk", timeline.ActiveClip(item)!.Name);
        Assert.Single(scene.Objects);
    }

    [Fact]
    public void AddKeyCreatesTrackWithStableTargetPropertyAndIdentifiers()
    {
        var (_, _, timeline, item) = Create(); var clip = timeline.CreateClip(item.Id)!;
        Assert.True(timeline.AddOrUpdateKeyframe(item.Id, clip.Id, AnimationProperty.PositionX, 1.24, 300));
        var track = Assert.Single(timeline.ActiveClip(item)!.Tracks); var key = Assert.Single(track.Keyframes);
        Assert.NotEqual(Guid.Empty, track.Id); Assert.NotEqual(Guid.Empty, key.Id); Assert.Equal(item.Id, track.TargetObjectId); Assert.Equal(AnimationProperty.PositionX, track.Property); Assert.Equal(1.24, key.Time, 6); Assert.Equal(300, key.Value);
    }

    [Theory]
    [InlineData(.37)]
    [InlineData(1.63)]
    public void TimeSnapSupportsHundredthSecondPlacement(double time)
    {
        var (_,_,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id)!; Assert.True(timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,time,45)); Assert.Equal(time,clip.Tracks.Single().Keyframes.Single().Time,8);
    }

    [Fact]
    public void CopyPasteCreatesIndependentKeysWithNewIdsAndOneUndoAction()
    {
        var (scene,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Copy",3)!; item.Transform.Scale=new(1.5f,.75f); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,1,item); var original=clip.Tracks.Single().Keyframes.Single(); var clipboard=timeline.CopyKeyframes(item.Id,clip.Id,[original.Id]); Assert.NotNull(clipboard);
        var pasted=timeline.PasteKeyframes(item.Id,clip.Id,clipboard!,2); var pastedId=Assert.Single(pasted); Assert.NotEqual(original.Id,pastedId); var copy=clip.Tracks.Single().Keyframes.Single(key=>key.Id==pastedId); Assert.Equal(2,copy.Time); Assert.Equal(original.Value,copy.Value); Assert.Equal(original.ValueY,copy.ValueY); Assert.Equal(original.Interpolation,copy.Interpolation);
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Single(clip.Tracks.Single().Keyframes); Assert.True(history.Redo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal(2,clip.Tracks.Single().Keyframes.Count);
    }

    [Fact]
    public void DuplicatePreservesGroupIntervalsAvoidsOccupiedTimeAndUndoRedoIsSingleAction()
    {
        var (scene,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Duplicate",4)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1,10); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1.5,20); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,99); var selected=clip.Tracks.Single().Keyframes.Where(key=>key.Time is 1 or 1.5).Select(key=>key.Id).ToArray();
        var duplicates=timeline.DuplicateKeyframes(item.Id,clip.Id,selected,.5); Assert.Equal(2,duplicates.Count); var times=clip.Tracks.Single().Keyframes.Select(key=>key.Time).ToArray(); Assert.Equal(5,times.Length); Assert.Equal(1,times[0],8); Assert.Equal(1.5,times[1],8); Assert.Equal(1.51,times[2],8); Assert.Equal(2,times[3],8); Assert.Equal(2.01,times[4],8); Assert.Equal([10d,20d],clip.Tracks.Single().Keyframes.Where(key=>duplicates.Contains(key.Id)).OrderBy(key=>key.Time).Select(key=>key.Value));
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal(3,clip.Tracks.Single().Keyframes.Count); Assert.True(history.Redo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal(5,clip.Tracks.Single().Keyframes.Count);
    }

    [Fact]
    public void ClipboardCanPasteSupportedTransformPropertyIntoAnotherObjectWithoutSharingIds()
    {
        var scene=new Scene(); var history=new SceneEditor(scene); var source=history.AddText(); var target=history.AddText(); var timeline=new AnimationTimelineEditor(history); var sourceClip=timeline.CreateClip(source.Id,"Source",2)!; timeline.AddOrUpdateKeyframe(source.Id,sourceClip.Id,AnimationProperty.Opacity,.5,.4); var original=sourceClip.Tracks.Single().Keyframes.Single(); var clipboard=timeline.CopyKeyframes(source.Id,sourceClip.Id,[original.Id])!; var targetClip=timeline.CreateClip(target.Id,"Target",2)!; var ids=timeline.PasteKeyframes(target.Id,targetClip.Id,clipboard,1); var pasted=Assert.Single(targetClip.Tracks.Single().Keyframes); Assert.Equal(.4,pasted.Value); Assert.Equal(1,pasted.Time); Assert.NotEqual(original.Id,pasted.Id); Assert.Equal(ids.Single(),pasted.Id);
    }

    [Fact]
    public void DuplicateTimeUpdatesExistingKeyAndMoveIsClampedToDuration()
    {
        var (_, history, timeline, item) = Create(); var clip = timeline.CreateClip(item.Id)!; timeline.SetDuration(item.Id, clip.Id, 2);
        timeline.AddOrUpdateKeyframe(item.Id, clip.Id, AnimationProperty.Rotation, 1, 10);
        timeline.AddOrUpdateKeyframe(item.Id, clip.Id, AnimationProperty.Rotation, 1.004, 20);
        var track = Assert.Single(timeline.ActiveClip(item)!.Tracks); Assert.Single(track.Keyframes); Assert.Equal(20, track.Keyframes[0].Value);
        Assert.True(timeline.MoveKeyframe(item.Id, clip.Id, AnimationProperty.Rotation, 1, 9)); Assert.Equal(2, track.Keyframes[0].Time);
        Assert.True(history.Undo()); item=history.Scene.Objects.Single(); Assert.Equal(1, Assert.Single(timeline.ActiveClip(item)!.Tracks).Keyframes[0].Time);
    }

    [Fact]
    public void GroupMoveIntoOccupiedTimeUsesExistingMergeSemanticsWithoutDuplicates()
    {
        var (scene,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Merge",3)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1,10); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,20); var moving=clip.Tracks.Single().Keyframes.Single(key=>key.Time==1);
        Assert.True(timeline.MoveKeyframes(item.Id,clip.Id,[moving.Id],1)); var merged=Assert.Single(clip.Tracks.Single().Keyframes); Assert.Equal(2,merged.Time); Assert.Equal(10,merged.Value);
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal([1d,2d],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
    }

    [Fact]
    public void EditAndDeleteKeyAreEachSingleUndoActions()
    {
        var (_, history, timeline, item) = Create(); var clip = timeline.CreateClip(item.Id)!; timeline.AddOrUpdateKeyframe(item.Id, clip.Id, AnimationProperty.Opacity, 0, 1);
        Assert.True(timeline.ChangeKeyframeValue(item.Id, clip.Id, AnimationProperty.Opacity, 0, .25)); Assert.Equal(.25, Key(timeline,item).Value);
        Assert.True(history.Undo()); item=history.Scene.Objects.Single(); Assert.Equal(1, Key(timeline,item).Value);
        Assert.True(history.Redo()); item=history.Scene.Objects.Single(); Assert.Equal(.25, Key(timeline,item).Value);
        Assert.True(timeline.DeleteKeyframe(item.Id, clip.Id, AnimationProperty.Opacity, 0)); Assert.Empty(timeline.ActiveClip(item)!.Tracks);
        Assert.True(history.Undo()); item=history.Scene.Objects.Single(); Assert.Equal(.25, Key(timeline,item).Value);
    }

    [Fact]
    public void MixedSceneAndTimelineEditsUndoInExactOrder()
    {
        var (scene, history, timeline, item) = Create(); var clip = timeline.CreateClip(item.Id)!;
        var moved = new Transform { Position=new(50,60), Size=item.Transform.Size, Scale=item.Transform.Scale, Rotation=item.Transform.Rotation, Opacity=item.Transform.Opacity };
        history.SetTransform(item.Id,moved); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,1,50); history.Rename(item.Id,"Hero");
        Assert.True(history.Undo()); Assert.Equal("Text", scene.Objects.Single().Name);
        Assert.True(history.Undo()); Assert.Empty(timeline.ActiveClip(scene.Objects.Single())!.Tracks);
        Assert.True(history.Undo()); Assert.Equal(Vector2.Zero, scene.Objects.Single().Transform.Position);
    }

    [Fact]
    public void EvaluationAndPlayerPreviewNeverMutateSceneTransform()
    {
        var (_, _, timeline, item) = Create(); item.Transform.Position=new(100,25); var clip=timeline.CreateClip(item.Id,"Animation",1)!;
        timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,0,100); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,1,500);
        var player=new AnimationPlayer(timeline.ActiveClip(item)!); player.Seek(.5); var effective=player.Evaluate(item);
        Assert.Equal(300,effective.Position.X); Assert.Equal(100,item.Transform.Position.X);
        player.Play(); player.Update(1); Assert.False(player.IsPlaying); player.Stop(); Assert.Equal(100,player.Evaluate(item).Position.X);
    }

    [Fact]
    public void NewKeyUsesManuallyEditedBaseValueInsteadOfExistingTrackPreview()
    {
        var (_,_,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Move",2)!; item.Transform.Position=new(100,0);
        timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,0,AnimationTimelineEditor.BasePropertyValue(item,AnimationProperty.PositionX));
        item.Transform.Position=new(600,0); var preview=AnimationEvaluator.EvaluateTransform(clip,2,item); Assert.Equal(100,preview.Position.X);
        timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,2,AnimationTimelineEditor.BasePropertyValue(item,AnimationProperty.PositionX));
        Assert.Equal(350,AnimationEvaluator.EvaluateTransform(clip,1,item).Position.X); Assert.Equal(600,clip.Tracks.Single().Keyframes.Last().Value);
    }

    [Fact]
    public void PositionAndScaleKeyRecordingCreatesPairedIndependentTracksInOneUndoAction()
    {
        var (scene,history,timeline,item)=Create(); item.Transform.Position=new(100,100); item.Transform.Scale=new(1,1); var clip=timeline.CreateClip(item.Id,"Diagonal",2)!;
        timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Position,0,item); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,0,item);
        item.Transform.Position=new(600,600); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Position,2,item); item.Transform.Scale=new(2,2); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,2,item);
        var midpoint=AnimationEvaluator.EvaluateTransform(clip,1,item); Assert.Equal(new Vector2(350,350),midpoint.Position); Assert.Equal(new Vector2(1.5f,1.5f),midpoint.Scale); Assert.Equal(2,clip.Tracks.Count);
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Single(clip.Tracks.Single(track=>track.Property==AnimationProperty.Scale).Keyframes); Assert.Equal(2,clip.Tracks.Single(track=>track.Property==AnimationProperty.Position).Keyframes.Count);
    }

    [Fact]
    public void CompoundPositionCanCreateOneHundredKeysWithoutDuplicatesOrCrash()
    {
        var (_,_,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Many Keys",10)!;
        for (var index=0;index<100;index++) { item.Transform.Position=new(index,index*2); Assert.True(timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Position,index/10d,item)); }
        var track=Assert.Single(clip.Tracks); Assert.Equal(AnimationProperty.Position,track.Property); Assert.Equal(100,track.Keyframes.Count); Assert.Equal(100,track.Keyframes.Select(key=>key.Id).Distinct().Count()); Assert.All(track.Keyframes,key=>Assert.NotNull(key.ValueY));
    }

    [Fact]
    public void KeyframeSelectionSupportsSingleCtrlToggleAndClearWithoutHistory()
    {
        var selection=new KeyframeSelection(); var first=Guid.NewGuid(); var second=Guid.NewGuid(); var third=Guid.NewGuid(); selection.Click(first,false); Assert.Equal([first],selection.Ids);
        selection.Click(second,true); selection.Click(third,true); Assert.True(selection.Ids.SetEquals([first,second,third])); selection.Click(second,true); Assert.True(selection.Ids.SetEquals([first,third])); selection.Clear(); Assert.Empty(selection.Ids);
    }

    [Fact]
    public void GroupMovePreservesIntervalsClampsBoundsAndIsOneUndoRedoAction()
    {
        var (scene,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Keys",3)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1,10); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1.5,20); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,30); var ids=clip.Tracks.Single().Keyframes.Select(key=>key.Id).ToArray();
        Assert.True(timeline.MoveKeyframes(item.Id,clip.Id,ids,.5)); Assert.Equal([1.5,2,2.5],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal([1,1.5,2],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
        Assert.True(history.Redo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal([1.5,2,2.5],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
        ids=clip.Tracks.Single().Keyframes.Select(key=>key.Id).ToArray(); Assert.True(timeline.MoveKeyframes(item.Id,clip.Id,ids,10)); Assert.Equal([2,2.5,3],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
        item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; ids=clip.Tracks.Single().Keyframes.Select(key=>key.Id).ToArray(); Assert.True(timeline.MoveKeyframes(item.Id,clip.Id,ids,-10)); Assert.Equal([0,.5,1],clip.Tracks.Single().Keyframes.Select(key=>key.Time));
    }

    [Fact]
    public void GroupDeleteAndUndoRedoAffectAllSelectedKeysAsOneAction()
    {
        var (scene,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Keys",3)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,0,1); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,1,.5); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,2,0); var ids=clip.Tracks.Single().Keyframes.Skip(1).Select(key=>key.Id).ToArray();
        Assert.True(timeline.DeleteKeyframes(item.Id,clip.Id,ids)); Assert.Single(clip.Tracks.Single().Keyframes); Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal(3,clip.Tracks.Single().Keyframes.Count); Assert.True(history.Redo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Single(clip.Tracks.Single().Keyframes);
    }

    [Fact]
    public void DeleteAllKeysReturnsEveryPropertyToBaseAndUndoRedoReevaluatesFreshData()
    {
        var (scene,history,timeline,item)=Create(); item.Transform.Position=new(100,100); item.Transform.Scale=new(1,1); item.Transform.Rotation=5; item.Transform.Opacity=.9f; var clip=timeline.CreateClip(item.Id,"All",2)!;
        item.Transform.Position=new(600,500); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Position,2,item); item.Transform.Scale=new(2,.5f); timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,2,item); item.Transform.Rotation=90; timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,item); item.Transform.Opacity=.2f; timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,2,item);
        var animated=AnimationEvaluator.EvaluateTransform(clip,2,item); Assert.Equal(new Vector2(600,500),animated.Position); var ids=clip.Tracks.SelectMany(track=>track.Keyframes).Select(key=>key.Id).ToArray(); Assert.True(timeline.DeleteKeyframes(item.Id,clip.Id,ids)); Assert.Empty(clip.Tracks); var reset=AnimationEvaluator.EvaluateTransform(clip,2,item); Assert.Equal(item.Transform.Position,reset.Position); Assert.Equal(item.Transform.Scale,reset.Scale); Assert.Equal(item.Transform.Rotation,reset.Rotation); Assert.Equal(item.Transform.Opacity,reset.Opacity);
        Assert.True(history.Undo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Equal(4,clip.Tracks.Count); Assert.True(history.Redo()); item=scene.Objects.Single(); clip=timeline.ActiveClip(item)!; Assert.Empty(clip.Tracks);
    }

    [Fact]
    public void DeleteTrackResetsOnlyThatPropertyAndDeletingClipLeavesBaseUntouched()
    {
        var (_,_,timeline,item)=Create(); item.Transform.Position=new(10,20); item.Transform.Scale=new(1,1); item.Transform.Rotation=5; item.Transform.Opacity=.8f; var clip=timeline.CreateClip(item.Id,"Partial",2)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,0,0); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,90); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,0,1); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,2,0);
        Assert.True(timeline.DeleteTrack(item.Id,clip.Id,AnimationProperty.Rotation)); var value=AnimationEvaluator.EvaluateTransform(clip,1,item); Assert.Equal(5,value.Rotation); Assert.Equal(.5f,value.Opacity); Assert.Equal(item.Transform.Position,value.Position); Assert.Equal(item.Transform.Scale,value.Scale); Assert.True(timeline.DeleteClip(item.Id,clip.Id)); Assert.Null(timeline.ActiveClip(item)); Assert.Equal(new Vector2(10,20),item.Transform.Position);
    }

    [Fact]
    public void DeleteMiddleKeyRecalculatesAndNewKeyAfterDeleteUsesBaseWithoutGhostValues()
    {
        var (_,_,timeline,item)=Create(); item.Transform.Rotation=12; var clip=timeline.CreateClip(item.Id,"Rotation",2)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,0,0); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1,10); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,2,90); var middle=clip.Tracks.Single().Keyframes.Single(key=>key.Time==1);
        Assert.True(timeline.DeleteKeyframes(item.Id,clip.Id,[middle.Id])); Assert.Equal(67.5,AnimationEvaluator.EvaluateTransform(clip,1.5,item).Rotation); var remaining=clip.Tracks.Single().Keyframes.Select(key=>key.Id).ToArray(); Assert.True(timeline.DeleteKeyframes(item.Id,clip.Id,remaining)); Assert.Equal(12,AnimationEvaluator.EvaluateTransform(clip,1,item).Rotation); item.Transform.Rotation=33; Assert.True(timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,0,item)); Assert.Equal(33,clip.Tracks.Single().Keyframes.Single().Value);
    }

    [Fact]
    public void SeekPauseStopAndPreviewDoNotCreateUndoHistoryOrModifyKeys()
    {
        var (_,history,timeline,item)=Create(); var clip=timeline.CreateClip(item.Id,"Move",2)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,0,100); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,2,600);
        while (history.CanUndo) history.Undo();
        // Recreate a detached preview fixture: player operations are deliberately outside SceneEditor history.
        var previewItem=new GameObject { Id=item.Id }; var previewClip=new AnimationClip { Duration=2, Tracks=[new AnimationTrack { TargetObjectId=item.Id, Property=AnimationProperty.PositionX, Keyframes=[new Keyframe { Time=0,Value=100 },new Keyframe { Time=2,Value=600 }] }] };
        var jsonBefore=System.Text.Json.JsonSerializer.Serialize(previewClip); var player=new AnimationPlayer(previewClip); player.Seek(1); Assert.Equal(350,player.Evaluate(previewItem).Position.X); player.Play(); player.Pause(); Assert.Equal(350,player.Evaluate(previewItem).Position.X); player.Stop(); player.Seek(0); Assert.Equal(100,player.Evaluate(previewItem).Position.X);
        Assert.Equal(jsonBefore,System.Text.Json.JsonSerializer.Serialize(previewClip)); Assert.False(history.CanUndo);
    }

    [Fact]
    public void DeletingTargetObjectRemovesItsEmbeddedTimelineWithoutBrokenReferences()
    {
        var (scene, history, timeline, item)=Create(); var clip=timeline.CreateClip(item.Id)!; timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.ScaleX,0,1);
        Assert.True(history.Delete(item.Id)); Assert.Empty(scene.Objects); Assert.True(history.Undo());
        var restored=Assert.Single(scene.Objects); Assert.Equal(restored.Id, Assert.Single(timeline.ActiveClip(restored)!.Tracks).TargetObjectId);
    }

    [Fact]
    public void ManualTransformSynchronizesAnimationBaseAndNewKeysUseCurrentEditorState()
    {
        var (_,history,timeline,item)=Create(); item.Transform.Position=new(100,100); var clip=timeline.CreateClip(item.Id,"Manual",2)!;
        var edited=new Transform { Position=new(300,400),Size=item.Transform.Size,Scale=new(2,.5f),Rotation=45,Opacity=.5f };
        Assert.True(history.SetTransform(item.Id,edited)); var animation=item.GetComponent<AnimationComponent>()!;
        Assert.Equal(edited.Position,animation.BaseTransform.Position); Assert.Equal(edited.Scale,animation.BaseTransform.Scale); Assert.Equal(edited.Rotation,animation.BaseTransform.Rotation); Assert.Equal(edited.Opacity,animation.BaseTransform.Opacity);
        foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) Assert.True(timeline.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,1,item));
        var position=clip.Tracks.Single(track=>track.Property==AnimationProperty.Position).Keyframes.Single(); Assert.Equal(300,position.Value); Assert.Equal(400,position.ValueY);
        var scale=clip.Tracks.Single(track=>track.Property==AnimationProperty.Scale).Keyframes.Single(); Assert.Equal(2,scale.Value); Assert.Equal(.5,scale.ValueY);
        Assert.Equal(45,clip.Tracks.Single(track=>track.Property==AnimationProperty.Rotation).Keyframes.Single().Value); Assert.Equal(.5,clip.Tracks.Single(track=>track.Property==AnimationProperty.Opacity).Keyframes.Single().Value);
    }

    [Fact]
    public void PausingPreviewForManualTransformPreservesCurrentTimeAndNextSeekUsesRequestedTime()
    {
        var (_,history,timeline,item)=Create(); item.Transform.Position=new(100,100); var clip=timeline.CreateClip(item.Id,"Time",2)!;
        timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,0,100); timeline.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.PositionX,2,600);
        var player=new AnimationPlayer(clip); player.Seek(1.5); player.Pause(); var edited=new Transform { Position=new(300,400),Size=item.Transform.Size,Scale=new(2,.5f),Rotation=45,Opacity=.5f }; Assert.True(history.SetTransform(item.Id,edited));
        Assert.Equal(1.5,player.CurrentTime); player.Seek(1.6); Assert.Equal(1.6,player.CurrentTime); Assert.Equal(500,player.Evaluate(item,item.GetComponent<AnimationComponent>()!.BaseTransform).Position.X);
        player.Stop(); Assert.Equal(0,player.CurrentTime);
    }

    private static (Scene Scene, SceneEditor History, AnimationTimelineEditor Timeline, GameObject Item) Create()
    {
        var scene=new Scene(); var history=new SceneEditor(scene); var item=history.AddText(); return (scene,history,new AnimationTimelineEditor(history),item);
    }
    private static Keyframe Key(AnimationTimelineEditor timeline, GameObject item) => Assert.Single(Assert.Single(timeline.ActiveClip(item)!.Tracks).Keyframes);
}
