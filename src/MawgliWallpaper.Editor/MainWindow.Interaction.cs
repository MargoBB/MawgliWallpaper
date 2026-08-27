using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MawgliWallpaper.Core;
using System.Windows.Media;
using WpfComboBox=System.Windows.Controls.ComboBox;
using WpfKeyEventArgs=System.Windows.Input.KeyEventArgs;
using WpfMouseEventArgs=System.Windows.Input.MouseEventArgs;
using WpfTextBox=System.Windows.Controls.TextBox;
using WpfCursors=System.Windows.Input.Cursors;

namespace MawgliWallpaper.Editor;

public partial class MainWindow
{
    private static readonly InteractionActionType[] InspectorInteractionActions=Enum.GetValues<InteractionActionType>();
    private readonly Dictionary<Guid,EvaluatedTransform> _interactionOverrides=[];
    private InteractionEventType _selectedInteractionEvent=InteractionEventType.LeftClick;
    private IEnumerable<WpfComboBox> InteractionBoxes => [OnClickActionBox,OnMoveActionBox,OnEnterActionBox,OnLeaveActionBox,OnDownActionBox,OnUpActionBox,OnRightActionBox,OnMiddleActionBox];

    private void InteractionPreview_Changed(object sender,RoutedEventArgs e)
    {
        _interactionInput.Reset();
        if (InteractionPreviewButton.IsChecked==true) { SceneCanvas.Cursor=WpfCursors.Arrow; StatusText.Text="Interaction Preview enabled"; return; }
        foreach (var id in _interactionOverrides.Keys.ToArray()) if (_project.Scene.Objects.FirstOrDefault(item=>item.Id==id) is { } item) UpdateObjectVisual(item,SelectionDisplayedTransform(item));
        _interactionOverrides.Clear(); SceneCanvas.Cursor=WpfCursors.Arrow; StatusText.Text="Edit mode";
    }

    private void RefreshInteractionInspector(GameObject item)
    {
        var interaction=item.GetComponent<InteractionComponent>();
        InteractionEnabledBox.IsChecked=interaction?.Enabled==true;
        foreach (var box in InteractionBoxes) { if (box.ItemsSource is null) box.ItemsSource=InspectorInteractionActions; var eventType=Enum.Parse<InteractionEventType>((string)box.Tag); box.SelectedItem=interaction?.Bindings.GetValueOrDefault(eventType)?.Action ?? InteractionActionType.None; }
        RefreshInteractionParameters(interaction);
    }

    private void InteractionEnabled_Changed(object sender,RoutedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item) return; var enabled=InteractionEnabledBox.IsChecked==true;
        var changed=_sceneEditor.UpdateObject(item.Id,target=> { var component=target.GetComponent<InteractionComponent>(); if (component is null && enabled) { component=new(); target.Components.Add(component); } if (component is not null) component.Enabled=enabled; });
        if (changed) { SetDirty(true);UpdateCommandStates();StatusText.Text=enabled ? "Interaction enabled" : "Interaction disabled"; }
    }

    private void InteractionAction_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_updatingInspector || sender is not WpfComboBox { Tag:string tag,SelectedItem:InteractionActionType action } || Selected is not { } item || !Enum.TryParse<InteractionEventType>(tag,out var eventType)) return;
        _selectedInteractionEvent=eventType;
        var changed=_sceneEditor.UpdateObject(item.Id,target=>
        {
            var interaction=target.GetComponent<InteractionComponent>();
            if (interaction is null && action!=InteractionActionType.None) { interaction=new(); target.Components.Add(interaction); }
            if (interaction is null) return; if (action==InteractionActionType.None) interaction.Bindings.Remove(eventType); else { var binding=interaction.Binding(eventType); binding.Action=action; ApplyDefaultParameters(binding); }
        });
        if (changed) { SetDirty(true); UpdateCommandStates(); StatusText.Text=$"{eventType}: {action}"; }
        _updatingInspector=true; RefreshInteractionParameters(item.GetComponent<InteractionComponent>()); _updatingInspector=false;
    }

    private void RefreshInteractionParameters(InteractionComponent? interaction)
    {
        var binding=interaction?.Bindings.GetValueOrDefault(_selectedInteractionEvent); var clips=Selected?.GetComponent<AnimationComponent>()?.Clips ?? []; InteractionClipBox.ItemsSource=clips; InteractionClipBox.SelectedItem=binding is null ? null : binding.AnimationClipId!=Guid.Empty ? clips.FirstOrDefault(clip=>clip.Id==binding.AnimationClipId) : clips.FirstOrDefault(); InteractionSelectedEventText.Text=_selectedInteractionEvent.ToString(); InteractionValueBox.Text=(binding?.Value ?? 0).ToString("0.###",CultureInfo.InvariantCulture); InteractionValueYBox.Text=(binding?.ValueY ?? 0).ToString("0.###",CultureInfo.InvariantCulture);
    }
    private void InteractionClip_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item || InteractionClipBox.SelectedItem is not AnimationClip clip) return; var changed=_sceneEditor.UpdateObject(item.Id,target=> { var binding=target.GetComponent<InteractionComponent>()?.Bindings.GetValueOrDefault(_selectedInteractionEvent); if (binding is not null) binding.AnimationClipId=clip.Id; }); if (changed) { SetDirty(true);UpdateCommandStates();StatusText.Text=$"Interaction animation: {clip.Name}"; }
    }
    private void InteractionValue_KeyDown(object sender,WpfKeyEventArgs e) { if (e.Key==Key.Enter) { InteractionValue_Commit(sender,e);Keyboard.ClearFocus();e.Handled=true; } }
    private void InteractionValue_Commit(object sender,RoutedEventArgs e)
    {
        if (_updatingInspector || sender is not WpfTextBox { Tag:string axis } box || Selected is not { } item || !double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)) return;
        var changed=_sceneEditor.UpdateObject(item.Id,target=> { var binding=target.GetComponent<InteractionComponent>()?.Bindings.GetValueOrDefault(_selectedInteractionEvent); if (binding is null) return; if (axis=="ValueY") binding.ValueY=value; else binding.Value=value; });
        if (changed) { SetDirty(true);UpdateCommandStates();StatusText.Text=$"{_selectedInteractionEvent} parameter updated"; }
    }

    private static void ApplyDefaultParameters(InteractionBinding binding)
    {
        if (binding.Action==InteractionActionType.Move && binding.Value==0 && binding.ValueY==0) binding.Value=10;
        else if (binding.Action==InteractionActionType.Rotate && binding.Value==0) binding.Value=15;
        else if (binding.Action==InteractionActionType.Scale && binding.Value==0) binding.Value=binding.ValueY=1.1;
        else if (binding.Action==InteractionActionType.SetOpacity && binding.Value==0) binding.Value=.5;
    }

    private GameObject? InteractionHit(System.Windows.Point point) => SceneHitTester.Topmost(_project.Scene,new Vector2((float)point.X,(float)point.Y),item=>_interactionOverrides.GetValueOrDefault(item.Id,SelectionDisplayedTransform(item)));
    private void DispatchInteractions(IEnumerable<InteractionDispatch> dispatches)
    {
        foreach (var dispatch in dispatches)
        {
            var item=_project.Scene.Objects.FirstOrDefault(candidate=>candidate.Id==dispatch.ObjectId); var interaction=item?.GetComponent<InteractionComponent>(); var binding=interaction?.Bindings.GetValueOrDefault(dispatch.EventType); if (item is null || interaction?.Enabled!=true || binding is null) continue;
            var animation=item.GetComponent<AnimationComponent>(); var clip=binding.AnimationClipId!=Guid.Empty ? animation?.Clips.FirstOrDefault(candidate=>candidate.Id==binding.AnimationClipId) : PreviewClip(item); var displayed=_interactionOverrides.GetValueOrDefault(item.Id,SelectionDisplayedTransform(item)); var result=InteractionActionExecutor.Execute(binding,item,clip,_timelinePlayer,displayed); if (!result.Handled) continue;
            if (binding.Action==InteractionActionType.ResetAnimation) _interactionOverrides.Remove(item.Id);
            if (result.VisualTransform is { } transform) { _interactionOverrides[item.Id]=transform; UpdateObjectVisual(item,transform); }
            else { _timelineTimestamp=Stopwatch.GetTimestamp(); ApplyTimelinePreview(); UpdateTimelinePosition(); }
            StatusText.Text=$"{item.Name}: {dispatch.EventType} → {binding.Action}";
        }
    }

    private bool ProcessInteractionDown(MouseButtonEventArgs e)
    {
        if (InteractionPreviewButton.IsChecked!=true || _panning) return false; var point=e.GetPosition(SceneCanvas); var hit=InteractionHit(point); var button=e.ChangedButton switch { MouseButton.Left=>PointerButton.Left,MouseButton.Right=>PointerButton.Right,MouseButton.Middle=>PointerButton.Middle,_=>(PointerButton?)null }; if (button is null) return false; DispatchInteractions(_interactionInput.Down(hit?.Id,button.Value,point.X,point.Y)); SceneCanvas.CaptureMouse(); return true;
    }
    private bool ProcessInteractionMove(WpfMouseEventArgs e)
    {
        if (InteractionPreviewButton.IsChecked!=true) return false; var point=e.GetPosition(SceneCanvas); DispatchInteractions(_interactionInput.Move(InteractionHit(point)?.Id,point.X,point.Y,e.LeftButton==MouseButtonState.Pressed)); return true;
    }
    private bool ProcessInteractionUp(MouseButtonEventArgs e)
    {
        if (InteractionPreviewButton.IsChecked!=true) return false; var point=e.GetPosition(SceneCanvas); var button=e.ChangedButton switch { MouseButton.Left=>PointerButton.Left,MouseButton.Right=>PointerButton.Right,MouseButton.Middle=>PointerButton.Middle,_=>(PointerButton?)null }; if (button is null) return false; DispatchInteractions(_interactionInput.Up(InteractionHit(point)?.Id,button.Value)); SceneCanvas.ReleaseMouseCapture(); return true;
    }
    private void PreviewViewport_MouseLeave(object sender,WpfMouseEventArgs e) { if (InteractionPreviewButton.IsChecked==true) DispatchInteractions(_interactionInput.Move(null,0,0,false)); }

    private object RunStage5InteractionSmoke(string sourceImage)
    {
        _project=_archive.CreateProject("Stage 5 interaction smoke"); _sceneEditor=new(_project.Scene); var asset=_archive.ImportImage(_project,sourceImage)!;
        var bottom=_sceneEditor.AddImage(asset.Id,"Bottom",new(200,200)); bottom.Transform.Position=new(100,100);
        var top=_sceneEditor.AddImage(asset.Id,"Top",new(160,120)); top.Transform.Position=new(120,120); top.Transform.Rotation=25; top.Transform.Scale=new(1.2f,.9f);
        _selectedId=top.Id; RefreshAll(); EnsureTimelineEditor(); var clip=_timelineEditor!.CreateClip(top.Id,"Click pulse",.5)!;
        top.Transform.Scale=new(1,1); _timelineEditor.AddOrUpdateTransformKeyframe(top.Id,clip.Id,AnimationProperty.Scale,0,top); top.Transform.Scale=new(1.2f,1.2f); _timelineEditor.AddOrUpdateTransformKeyframe(top.Id,clip.Id,AnimationProperty.Scale,.25,top); top.Transform.Scale=new(1,1); _timelineEditor.AddOrUpdateTransformKeyframe(top.Id,clip.Id,AnimationProperty.Scale,.5,top);
        top.Components.Add(new InteractionComponent { Bindings=new() { [InteractionEventType.LeftClick]=new() { Action=InteractionActionType.PlayAnimation },[InteractionEventType.MouseLeave]=new() { Action=InteractionActionType.ResetAnimation } } });
        _timelinePlayer.SetClip(clip); _timelinePlayer.Seek(0); ApplyTimelinePreview(); var sceneBefore=System.Text.Json.JsonSerializer.Serialize(_project.Scene); var undoBefore=_sceneEditor.CanUndo; _dragProfiler.Reset(); InteractionPreviewButton.IsChecked=true; InteractionPreview_Changed(InteractionPreviewButton,new RoutedEventArgs());
        var hit=SceneHitTester.Topmost(_project.Scene,new Vector2(170,160),item=>SelectionDisplayedTransform(item)); if (hit?.Id!=top.Id) throw new InvalidOperationException("Stage 5 Z-order/rotation/scale hit-test did not select top object.");
        DispatchInteractions(_interactionInput.Move(hit.Id,170,160,false)); DispatchInteractions(_interactionInput.Down(hit.Id,PointerButton.Left,170,160)); DispatchInteractions(_interactionInput.Up(hit.Id,PointerButton.Left)); if (!_timelinePlayer.IsPlaying || !ReferenceEquals(_timelinePlayer.CurrentClip,clip)) throw new InvalidOperationException("Stage 5 Click did not start own Animation."); _timelinePlayer.Update(.25); ApplyTimelinePreview(); var visual=_objectVisuals[top.Id]; var scale=(ScaleTransform)((TransformGroup)visual.RenderTransform).Children[0]; if (scale.ScaleX<1.19) throw new InvalidOperationException("Stage 5 Click Animation was not visible.");
        DispatchInteractions(_interactionInput.Move(null,0,0,false)); if (_timelinePlayer.CurrentTime!=0 || _timelinePlayer.IsPlaying) throw new InvalidOperationException("Stage 5 MouseLeave Reset did not return to first key.");
        var metrics=_dragProfiler.Snapshot(); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException("Stage 5 Interaction Preview rebuilt Canvas visuals."); if (System.Text.Json.JsonSerializer.Serialize(_project.Scene)!=sceneBefore || _sceneEditor.CanUndo!=undoBefore) throw new InvalidOperationException("Stage 5 Preview mutated Scene or Undo history.");
        var path=Path.Combine(Path.GetTempPath(),$"mawgli-stage5-interaction-{Guid.NewGuid():N}.mwp"); try { _archive.Save(_project,path); using var loaded=_archive.Load(path); var restored=loaded.Project.Scene.Objects.Single(item=>item.Id==top.Id).GetComponent<InteractionComponent>(); if (restored?.Binding(InteractionEventType.LeftClick).Action!=InteractionActionType.PlayAnimation) throw new InvalidOperationException("Stage 5 Interaction Save/Load failed."); } finally { if (File.Exists(path)) File.Delete(path); }
        InteractionPreviewButton.IsChecked=false; InteractionPreview_Changed(InteractionPreviewButton,new RoutedEventArgs()); _activeTransformOperation=TransformOperation.Move; _transformTool.Begin(top,TransformOperation.Move,new(0,0)); _transformTool.Update(new(10,10),TransformModifiers.None); _transformTool.End(); if (top.Transform.Position==new Vector2(120,120)) throw new InvalidOperationException("Stage 5 Edit mode did not restore normal Transform input.");
        return new { Zoom=100,Kind="Image",ObjectCount=2,Operation="Stage5Interaction",Mode="Click→Play + Leave→Reset + Z-order + rotation + scale + edit mode + Save/Load",Metrics=metrics };
    }
}
