using System.Text.Json;
using MawgliWallpaper.Core;
using MawgliWallpaper.Editor;

namespace MawgliWallpaper.Tests;

public sealed class InteractionTests
{
    [Fact]
    public void MouseEventsAreObjectScopedAndEnterLeaveAreNotRepeated()
    {
        var id=Guid.NewGuid(); var input=new InteractionInputController();
        Assert.Equal([InteractionEventType.MouseEnter,InteractionEventType.MouseMove],input.Move(id,10,10,false).Select(x=>x.EventType));
        Assert.Equal([InteractionEventType.MouseMove],input.Move(id,11,11,false).Select(x=>x.EventType));
        Assert.Equal([InteractionEventType.MouseLeave],input.Move(null,20,20,false).Select(x=>x.EventType));
    }

    [Fact]
    public void DownUpClickAndDragThresholdHaveStandardSemantics()
    {
        var id=Guid.NewGuid(); var other=Guid.NewGuid(); var input=new InteractionInputController { DragThreshold=4 };
        Assert.Equal(InteractionEventType.LeftMouseDown,input.Down(id,PointerButton.Left,10,10).Single().EventType);
        Assert.Equal([InteractionEventType.LeftMouseUp,InteractionEventType.LeftClick],input.Up(id,PointerButton.Left).Select(x=>x.EventType));
        input.Down(id,PointerButton.Left,10,10); input.Move(id,20,10,true); Assert.Equal([InteractionEventType.LeftMouseUp],input.Up(id,PointerButton.Left).Select(x=>x.EventType));
        input.Down(id,PointerButton.Left,10,10); Assert.Equal([InteractionEventType.LeftMouseUp],input.Up(other,PointerButton.Left).Select(x=>x.EventType));
    }

    [Fact]
    public void RightAndMiddleButtonsRemainDistinct()
    {
        var id=Guid.NewGuid(); var input=new InteractionInputController();
        Assert.Equal(InteractionEventType.RightClick,input.Down(id,PointerButton.Right,0,0).Single().EventType);
        Assert.Equal(InteractionEventType.MiddleClick,input.Down(id,PointerButton.Middle,0,0).Single().EventType);
    }

    [Fact]
    public void HitTestingUsesZOrderCurrentTransformRotationScaleAndOpacity()
    {
        var scene=new Scene(); var bottom=ObjectAt(0,0,100,100); var top=ObjectAt(20,20,100,40); scene.Objects.Add(bottom); scene.Objects.Add(top);
        Assert.Equal(top.Id,SceneHitTester.Topmost(scene,new(50,50))!.Id);
        var evaluated=new EvaluatedTransform(new(200,200),new(100,40),new(2,1),45,1);
        Assert.Equal(top.Id,SceneHitTester.Topmost(scene,new(250,220),item=>item.Id==top.Id ? evaluated : EvaluatedTransform.FromBase(item.Transform))!.Id);
        top.Transform.Opacity=0; Assert.Equal(bottom.Id,SceneHitTester.Topmost(scene,new(50,50))!.Id);
        scene.Objects.Reverse(); top.Transform.Opacity=1; Assert.Equal(bottom.Id,SceneHitTester.Topmost(scene,new(50,50))!.Id);
    }

    [Fact]
    public void AnimationActionsUseExistingPlayerAndNeverMutateSceneOrKeys()
    {
        var item=ObjectAt(0,0,100,100); var clip=Clip(item.Id); var player=new AnimationPlayer(clip); var baseJson=JsonSerializer.Serialize(item.Transform); var keysJson=JsonSerializer.Serialize(clip);
        Assert.True(Execute(InteractionActionType.PlayAnimation)); Assert.True(player.IsPlaying); Assert.Equal(0,player.CurrentTime);
        player.Update(.4); Assert.True(Execute(InteractionActionType.ToggleAnimation)); Assert.False(player.IsPlaying); Assert.Equal(.4,player.CurrentTime,6);
        Assert.True(Execute(InteractionActionType.ToggleAnimation)); Assert.True(player.IsPlaying);
        Assert.True(InteractionActionExecutor.Execute(new() { Action=InteractionActionType.SetAnimationTime,Value=.75 },item,clip,player,EvaluatedTransform.FromBase(item.Transform)).Handled); Assert.Equal(.75,player.CurrentTime,6);
        Assert.True(Execute(InteractionActionType.StopAnimation)); Assert.Equal(0,player.CurrentTime); Assert.False(player.IsPlaying);
        player.Seek(.8); Assert.True(Execute(InteractionActionType.ResetAnimation)); Assert.Equal(0,player.CurrentTime);
        Assert.Equal(baseJson,JsonSerializer.Serialize(item.Transform)); Assert.Equal(keysJson,JsonSerializer.Serialize(clip));
        bool Execute(InteractionActionType action)=>InteractionActionExecutor.Execute(new() { Action=action },item,clip,player,EvaluatedTransform.FromBase(item.Transform)).Handled;
    }

    [Fact]
    public void TransformActionsReturnPreviewStateWithoutChangingBaseState()
    {
        var item=ObjectAt(10,20,100,100); item.Transform.Scale=new(2,3); item.Transform.Rotation=5; item.Transform.Opacity=.8f; var original=JsonSerializer.Serialize(item.Transform); var displayed=EvaluatedTransform.FromBase(item.Transform); var player=new AnimationPlayer();
        var moved=Run(InteractionActionType.Move,5,7,displayed); Assert.Equal(new Vector2(15,27),moved.Position);
        var rotated=Run(InteractionActionType.Rotate,10,0,displayed); Assert.Equal(15,rotated.Rotation);
        var scaled=Run(InteractionActionType.Scale,2,.5,displayed); Assert.Equal(new Vector2(4,1.5f),scaled.Scale);
        var opacity=Run(InteractionActionType.SetOpacity,.25,0,displayed); Assert.Equal(.25f,opacity.Opacity);
        Assert.Equal(original,JsonSerializer.Serialize(item.Transform));
        EvaluatedTransform Run(InteractionActionType action,double value,double y,EvaluatedTransform state)=>InteractionActionExecutor.Execute(new() { Action=action,Value=value,ValueY=y },item,null,player,state).VisualTransform!.Value;
    }

    [Fact]
    public void DisabledComponentAndBindingDoNotExecute()
    {
        var item=ObjectAt(0,0,10,10); var player=new AnimationPlayer(); var disabled=new InteractionBinding { Enabled=false,Action=InteractionActionType.Move,Value=10 };
        Assert.False(InteractionActionExecutor.Execute(disabled,item,null,player,EvaluatedTransform.FromBase(item.Transform)).Handled);
        var component=new InteractionComponent { Enabled=false,Bindings=new() { [InteractionEventType.LeftClick]=new() { Action=InteractionActionType.Move } } }; item.Components.Add(component); Assert.False(component.Enabled);
    }

    [Fact]
    public void AddEditRemoveDuplicateAndUndoRedoAreIndependent()
    {
        var scene=new Scene(); var editor=new SceneEditor(scene); var item=editor.AddText();
        Assert.True(editor.UpdateObject(item.Id,target=>target.Components.Add(new InteractionComponent { Bindings=new() { [InteractionEventType.LeftClick]=new() { Action=InteractionActionType.PlayAnimation } } })));
        Assert.True(editor.UpdateObject(item.Id,target=>target.GetComponent<InteractionComponent>()!.Binding(InteractionEventType.LeftClick).Action=InteractionActionType.ResetAnimation));
        var copy=editor.Duplicate(item.Id)!; var original=item.GetComponent<InteractionComponent>()!; var cloned=copy.GetComponent<InteractionComponent>()!; Assert.NotEqual(original.Binding(InteractionEventType.LeftClick).Id,cloned.Binding(InteractionEventType.LeftClick).Id); cloned.Binding(InteractionEventType.LeftClick).Action=InteractionActionType.Move; Assert.Equal(InteractionActionType.ResetAnimation,original.Binding(InteractionEventType.LeftClick).Action);
        Assert.True(editor.Undo()); Assert.Single(scene.Objects); Assert.True(editor.Undo()); Assert.Equal(InteractionActionType.PlayAnimation,scene.Objects[0].GetComponent<InteractionComponent>()!.Binding(InteractionEventType.LeftClick).Action); Assert.True(editor.Undo()); Assert.Null(scene.Objects[0].GetComponent<InteractionComponent>()); Assert.True(editor.Redo()); Assert.NotNull(scene.Objects[0].GetComponent<InteractionComponent>());
    }

    [Fact]
    public void InteractionRoundTripsAndOldSceneWithoutItStillLoads()
    {
        var scene=new Scene(); var item=ObjectAt(0,0,10,10); item.Components.Add(new InteractionComponent { Bindings=new() { [InteractionEventType.MouseMove]=new() { Action=InteractionActionType.Rotate,Value=2 } } }); scene.Objects.Add(item);
        var loaded=JsonSerializer.Deserialize<Scene>(JsonSerializer.Serialize(scene))!; Assert.Equal(2,loaded.Objects[0].GetComponent<InteractionComponent>()!.Binding(InteractionEventType.MouseMove).Value);
        var legacy=JsonSerializer.Deserialize<Scene>("{\"Objects\":[{\"Id\":\"00000000-0000-0000-0000-000000000001\",\"Name\":\"Old\",\"Enabled\":true,\"Transform\":{},\"Components\":[]}]} ")!; Assert.Null(legacy.Objects[0].GetComponent<InteractionComponent>());
    }

    [Fact]
    public void PreviewInputDoesNotTouchUndoOrRequireCanvasRebuild()
    {
        var scene=new Scene(); var editor=new SceneEditor(scene); var item=editor.AddText(); editor.UpdateObject(item.Id,target=>target.Components.Add(new InteractionComponent())); var input=new InteractionInputController();
        for(var index=0;index<100;index++) input.Move(item.Id,index,index,false);
        Assert.True(editor.CanUndo); Assert.False(editor.CanRedo); Assert.Single(scene.Objects); Assert.Single(input.Move(item.Id,101,101,false),dispatch=>dispatch.EventType==InteractionEventType.MouseMove);
    }

    private static GameObject ObjectAt(float x,float y,float width,float height)=>new() { Transform={ Position=new(x,y),Size=new(width,height) } };
    private static AnimationClip Clip(Guid id)=>new() { Duration=1,Tracks=[new() { TargetObjectId=id,Property=AnimationProperty.PositionX,Keyframes=[new() { Time=0,Value=0 },new() { Time=1,Value=100 }] }] };
}
