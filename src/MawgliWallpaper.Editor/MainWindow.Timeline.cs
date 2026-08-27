using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MawgliWallpaper.Core;
using WpfButton = System.Windows.Controls.Button;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfTextBox = System.Windows.Controls.TextBox;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace MawgliWallpaper.Editor;

public partial class MainWindow
{
    private static readonly AnimationProperty[] TimelineProperties = [AnimationProperty.Position, AnimationProperty.Scale, AnimationProperty.Rotation, AnimationProperty.Opacity];
    private static readonly AnimationProperty[] DisplayedTimelineProperties = [AnimationProperty.Position, AnimationProperty.Scale, AnimationProperty.Rotation, AnimationProperty.Opacity, AnimationProperty.PositionX, AnimationProperty.PositionY, AnimationProperty.ScaleX, AnimationProperty.ScaleY];
    private AnimationTimelineEditor? _timelineEditor;
    private Scene? _timelineScene;
    private readonly AnimationPlayer _timelinePlayer = new();
    private readonly HashSet<Guid> _previewedObjectIds=[];
    private bool _animationPreviewActive;
    private long _timelineTimestamp;
    private bool _updatingTimeline;
    private bool _draggingPlayhead;
    private AnimationProperty? _selectedKeyProperty;
    private double? _selectedKeyTime;
    private readonly KeyframeSelection _keyframeSelection=new();
    private readonly List<Line> _playheadLines = [];
    private readonly Dictionary<AnimationProperty, Canvas> _trackCanvases = [];
    private WpfButton? _dragKeyButton;
    private AnimationProperty _dragKeyProperty;
    private double _dragKeyOriginalTime;
    private double _dragKeyPreviewTime;
    private double _dragKeyDelta;
    private KeyframeClipboard? _keyframeClipboard;

    private AnimationClip? TimelineClip => Selected is { } item ? _timelineEditor?.ActiveClip(item) : null;

    private void EnsureTimelineEditor()
    {
        if (ReferenceEquals(_timelineScene, _project.Scene)) return;
        _timelineScene = _project.Scene; _timelineEditor = new(_sceneEditor); var initial=FirstPreviewClip(); _timelinePlayer.SetClip(initial); if (initial is not null) _timelinePlayer.Seek(0); _selectedKeyProperty = null; _selectedKeyTime = null;
        if (TimelinePropertyBox.Items.Count == 0) TimelinePropertyBox.ItemsSource = TimelineProperties;
    }

    private AnimationClip? PreviewClip(GameObject item) { var animation=item.GetComponent<AnimationComponent>(); return animation?.Clips.FirstOrDefault(clip=>clip.Id==animation.ActiveClipId) ?? animation?.Clips.FirstOrDefault(); }
    private AnimationClip? FirstPreviewClip() => _project.Scene.Objects.Select(PreviewClip).FirstOrDefault(clip=>clip is not null);

    private void TimelineToggle_Click(object sender, RoutedEventArgs e)
    {
        var show = TimelinePanel.Visibility != Visibility.Visible;
        TimelinePanel.Visibility = TimelineSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        TimelineSplitterRow.Height = show ? new GridLength(5) : new GridLength(0);
        TimelineRow.Height = show ? new GridLength(230) : new GridLength(0);
        TimelineToggleButton.IsEnabled = !show; if (show) RefreshTimeline();
    }

    private void RefreshTimeline()
    {
        EnsureTimelineEditor(); if (TimelinePanel.Visibility != Visibility.Visible) { ApplyTimelinePreview(); return; }
        _updatingTimeline = true; var item = Selected; var clip = TimelineClip;
        TimelineClipBox.ItemsSource = item?.GetComponent<AnimationComponent>()?.Clips; TimelineClipBox.SelectedItem = clip;
        TimelineObjectText.Text = item?.Name ?? string.Empty;
        TimelineEmptyText.Text = item is null ? "Select an object to edit animation" : clip is null ? "No Animation — use + Clip" : string.Empty;
        TimelineEmptyText.Visibility = clip is null ? Visibility.Visible : Visibility.Collapsed; TimelineContent.Visibility = clip is null ? Visibility.Collapsed : Visibility.Visible;
        if (clip is not null)
        {
            TimelineDurationBox.Text = clip.Duration.ToString("0.###", CultureInfo.InvariantCulture); TimelineLoopBox.IsChecked = clip.Loop;
            if (TimelinePropertyBox.SelectedItem is null) TimelinePropertyBox.SelectedItem = TimelineProperties[0];
            if (!ReferenceEquals(_timelinePlayer.CurrentClip, clip)) { if (_timelinePlayer.CurrentClip is null) { _timelinePlayer.SetClip(clip); _timelinePlayer.Seek(0); } else _timelinePlayer.SwitchClip(clip); }
            BuildTimelineVisuals(clip);
        }
        UpdateTimelinePosition(); _updatingTimeline = false; ApplyTimelinePreview();
    }

    private void BuildTimelineVisuals(AnimationClip clip)
    {
        _keyframeSelection.Retain(clip.Tracks.SelectMany(track=>track.Keyframes).Select(key=>key.Id));
        TimelineRulerCanvas.Children.Clear(); TimelineTracksPanel.Children.Clear(); _playheadLines.Clear(); _trackCanvases.Clear();
        TimelineRulerCanvas.UpdateLayout(); DrawRuler(TimelineRulerCanvas, clip);
        foreach (var track in clip.Tracks.Where(x => DisplayedTimelineProperties.Contains(x.Property)))
        {
            var grid = new Grid { Height = 30 }; grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(125) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new TextBlock { Text = track.Property.ToString(), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,0,0) });
            var canvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(23,27,37)), Tag=track.Property }; canvas.MouseLeftButtonDown+=TimelineTrackEmpty_MouseDown; Grid.SetColumn(canvas, 1); grid.Children.Add(canvas); _trackCanvases[track.Property] = canvas;
            canvas.SizeChanged += (_, _) => PositionTrackKeys(track, canvas, clip.Duration);
            foreach (var key in track.Keyframes) canvas.Children.Add(CreateKeyButton(track.Property, key));
            var playhead = CreatePlayhead(); canvas.Children.Add(playhead); _playheadLines.Add(playhead); TimelineTracksPanel.Children.Add(grid);
        }
    }

    private void DrawRuler(Canvas canvas, AnimationClip clip)
    {
        var width = Math.Max(1, canvas.ActualWidth); var step = clip.Duration > 10 ? 1d : .5;
        for (var time = 0d; time <= clip.Duration + .0001; time += step)
        {
            var x = TimeToX(time, clip.Duration, width); canvas.Children.Add(new Line { X1=x, X2=x, Y1=13, Y2=28, Stroke=new SolidColorBrush(Color.FromRgb(90,99,120)), StrokeThickness=1 });
            var label = new TextBlock { Text=time.ToString("0.#", CultureInfo.InvariantCulture), Foreground=Brushes.LightGray, FontSize=10 }; Canvas.SetLeft(label, x+2); Canvas.SetTop(label,0); canvas.Children.Add(label);
        }
        var playhead = CreatePlayhead(); canvas.Children.Add(playhead); _playheadLines.Add(playhead);
    }

    private WpfButton CreateKeyButton(AnimationProperty property, Keyframe key)
    {
        var selected = _keyframeSelection.Contains(key.Id);
        var button = new WpfButton { Content="◆", Width=18, Height=22, Padding=new Thickness(0), Foreground=selected ? Brushes.White : Brushes.Gold, Background=selected ? Brushes.DarkOrange : Brushes.Transparent, BorderThickness=new Thickness(0), Tag=new TimelineKeyTag(key.Id,property,key.Time), ToolTip=$"{key.Time:0.0}s  {key.Value:0.###}" };
        button.PreviewMouseLeftButtonDown += TimelineKey_MouseDown; button.PreviewMouseMove += TimelineKey_MouseMove; button.PreviewMouseLeftButtonUp += TimelineKey_MouseUp; return button;
    }
    private static Line CreatePlayhead() => new() { Stroke=Brushes.OrangeRed, StrokeThickness=2, Y1=0, Y2=30, IsHitTestVisible=false };
    private static double TimeToX(double time, double duration, double width) => duration <= 0 ? 0 : Math.Clamp(time/duration,0,1)*Math.Max(1,width);
    private static double XToTime(double x, double duration, double width) => TimelineCoordinateMapper.ToTime(x,duration,width);
    private double TimeFromSurfacePoint(UIElement source,System.Windows.Point point,AnimationClip clip) { var rulerPoint=source.TranslatePoint(point,TimelineRulerCanvas); return XToTime(rulerPoint.X,clip.Duration,TimelineRulerCanvas.ActualWidth); }

    private void PositionTrackKeys(AnimationTrack track, Canvas canvas, double duration)
    {
        foreach (var button in canvas.Children.OfType<WpfButton>()) if (button.Tag is TimelineKeyTag tag) { Canvas.SetLeft(button, TimeToX(tag.Time,duration,canvas.ActualWidth)-9); Canvas.SetTop(button,4); }
        UpdateTimelinePosition();
    }

    private void TimelineCreateClip_Click(object sender, RoutedEventArgs e) { if (Selected is not { } item || _timelineEditor is null) return; _timelineEditor.CreateClip(item.Id); SetDirty(true); RefreshTimeline(); UpdateCommandStates(); }
    private void TimelineDeleteClip_Click(object sender, RoutedEventArgs e) { if (Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null) return; _timelinePlayer.SetClip(null); ClearAnimationPreview(); _timelineEditor.DeleteClip(item.Id,clip.Id); SetDirty(true); RefreshTimeline(); UpdateCommandStates(); }
    private void TimelineClip_Changed(object sender, SelectionChangedEventArgs e) { if (_updatingTimeline || Selected is not { } item || TimelineClipBox.SelectedItem is not AnimationClip clip || _timelineEditor is null) return; _timelineEditor.SelectClip(item.Id,clip.Id); if (_timelinePlayer.CurrentClip is null) { _timelinePlayer.SetClip(clip); _timelinePlayer.Seek(0); } else _timelinePlayer.SwitchClip(clip); RefreshTimeline(); }
    private void TimelineClipName_Commit(object sender, RoutedEventArgs e) { if (_updatingTimeline || Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null) return; if (_timelineEditor.RenameClip(item.Id,clip.Id,TimelineClipBox.Text)) { SetDirty(true); RefreshTimeline(); UpdateCommandStates(); } }
    private void TimelinePlay_Click(object sender, RoutedEventArgs e) { if (TimelineClip is not { } clip) return; _timelinePlayer.Play(clip); _timelineTimestamp=Stopwatch.GetTimestamp(); }
    private void TimelinePause_Click(object sender, RoutedEventArgs e) => _timelinePlayer.Pause();
    private void TimelineStop_Click(object sender, RoutedEventArgs e) => StopTimelinePreview();
    private void StopTimelinePreview() { _timelinePlayer.Stop(); if (_timelinePlayer.CurrentClip is null) { ClearAnimationPreview(); return; } _timelinePlayer.Seek(0); ApplyTimelinePreview(); }
    private void TimelineDuration_KeyDown(object sender, WpfKeyEventArgs e) { if (e.Key==Key.Enter) { CommitTimelineDuration(); Keyboard.ClearFocus(); e.Handled=true; } }
    private void TimelineDuration_Commit(object sender, RoutedEventArgs e) => CommitTimelineDuration();
    private void CommitTimelineDuration() { if (_updatingTimeline || Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null) return; if (double.TryParse(TimelineDurationBox.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value) && _timelineEditor.SetDuration(item.Id,clip.Id,value)) { SetDirty(true); RefreshTimeline(); UpdateCommandStates(); } }
    private void TimelineLoop_Changed(object sender, RoutedEventArgs e) { if (_updatingTimeline || Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null) return; if (_timelineEditor.SetLoop(item.Id,clip.Id,TimelineLoopBox.IsChecked==true)) { SetDirty(true); RefreshTimeline(); UpdateCommandStates(); } }

    private void TimelineAddKeyframe_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item || TimelineClip is not { } clip || TimelinePropertyBox.SelectedItem is not AnimationProperty property || _timelineEditor is null) return;
        var time=AnimationTimelineEditor.Snap(_timelinePlayer.CurrentTime);
        if (_timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,time,item)) { _selectedKeyProperty=property; _selectedKeyTime=time; _keyframeSelection.Clear(); var key=clip.Tracks.First(track=>track.Property==property).Keyframes.First(candidate=>Math.Abs(candidate.Time-time)<.00001); _keyframeSelection.Click(key.Id,false); SetDirty(true); ApplyTimelinePreview(); RefreshTimeline(); UpdateCommandStates(); }
    }
    private void TimelineDeleteKeyframe_Click(object sender, RoutedEventArgs e) { if (Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null || _keyframeSelection.Ids.Count==0) return; if (_timelineEditor.DeleteKeyframes(item.Id,clip.Id,_keyframeSelection.Ids.ToArray())) { _keyframeSelection.Clear(); _selectedKeyProperty=null; _selectedKeyTime=null; SetDirty(true); ApplyTimelinePreview(); RefreshTimeline(); UpdateCommandStates(); } }
    private void TimelineCopyKeyframe_Click(object sender,RoutedEventArgs e)
    {
        if (Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null) return; _keyframeClipboard=_timelineEditor.CopyKeyframes(item.Id,clip.Id,_keyframeSelection.Ids.ToArray()); if (_keyframeClipboard is not null) StatusText.Text=$"Copied {_keyframeClipboard.Keys.Count} keyframe(s)";
    }
    private void TimelinePasteKeyframe_Click(object sender,RoutedEventArgs e)
    {
        if (Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null || _keyframeClipboard is null) return; var created=_timelineEditor.PasteKeyframes(item.Id,clip.Id,_keyframeClipboard,_timelinePlayer.CurrentTime); if (created.Count==0) return; SelectCreatedKeyframes(created); SetDirty(true); ApplyTimelinePreview(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text=$"Pasted {created.Count} keyframe(s)";
    }
    private void TimelineDuplicateKeyframe_Click(object sender,RoutedEventArgs e)
    {
        if (Selected is not { } item || TimelineClip is not { } clip || _timelineEditor is null || _keyframeSelection.Ids.Count==0) return; var created=_timelineEditor.DuplicateKeyframes(item.Id,clip.Id,_keyframeSelection.Ids.ToArray()); if (created.Count==0) return; SelectCreatedKeyframes(created); SetDirty(true); ApplyTimelinePreview(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text=$"Duplicated {created.Count} keyframe(s)";
    }
    private void SelectCreatedKeyframes(IReadOnlyCollection<Guid> ids)
    {
        var clip=TimelineClip; if (clip is null) return; _keyframeSelection.Clear(); foreach (var id in ids) _keyframeSelection.Click(id,true); var selected=clip.Tracks.SelectMany(track=>track.Keyframes.Where(key=>ids.Contains(key.Id)).Select(key=>(track.Property,key))).OrderBy(pair=>pair.key.Time).FirstOrDefault(); if (selected.key is null) return; _selectedKeyProperty=selected.Property; _selectedKeyTime=selected.key.Time; _timelinePlayer.Seek(selected.key.Time);
    }

    private void TimelineRuler_MouseDown(object sender, MouseButtonEventArgs e) { _draggingPlayhead=true; TimelineRulerCanvas.CaptureMouse(); SeekFromRuler(e); }
    private void TimelineRuler_MouseMove(object sender, WpfMouseEventArgs e) { if (_draggingPlayhead && e.LeftButton==MouseButtonState.Pressed) SeekFromRuler(e); }
    private void TimelineRuler_MouseUp(object sender, MouseButtonEventArgs e) { if (!_draggingPlayhead) return; SeekFromRuler(e); _draggingPlayhead=false; TimelineRulerCanvas.ReleaseMouseCapture(); }
    private void SeekFromRuler(WpfMouseEventArgs e) { if (TimelineClip is not { } clip) return; SeekTo(TimeFromSurfacePoint(TimelineRulerCanvas,e.GetPosition(TimelineRulerCanvas),clip)); }
    private void SeekTo(double time) { if (TimelineClip is not { } clip) return; _timelinePlayer.Seek(Math.Clamp(time,0,clip.Duration)); ApplyTimelinePreview(); }
    private void TimelineRuler_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_updatingTimeline || TimelineClip is not { } clip || e.NewSize.Width<=0) return; var oldPlayheads=_playheadLines.Where(line=>ReferenceEquals(line.Parent,TimelineRulerCanvas)).ToList(); foreach (var line in oldPlayheads) _playheadLines.Remove(line); TimelineRulerCanvas.Children.Clear(); DrawRuler(TimelineRulerCanvas,clip); foreach (var track in clip.Tracks) if (_trackCanvases.TryGetValue(track.Property,out var canvas)) PositionTrackKeys(track,canvas,clip.Duration); UpdateTimelinePosition();
    }

    private void TimelineKey_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not WpfButton { Tag: TimelineKeyTag tag } button) return; var control=Keyboard.Modifiers.HasFlag(ModifierKeys.Control); _keyframeSelection.Click(tag.Id,control); if (!_keyframeSelection.Contains(tag.Id)) { RefreshTimeline(); e.Handled=true; return; }
        _dragKeyButton=button; _dragKeyProperty=tag.Property; _dragKeyOriginalTime=_dragKeyPreviewTime=tag.Time; _dragKeyDelta=0; _selectedKeyProperty=tag.Property; _selectedKeyTime=tag.Time; button.CaptureMouse(); if (!control) SeekTo(tag.Time); RefreshKeySelectionVisuals(); e.Handled=true;
    }
    private void TimelineKey_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_dragKeyButton is null || e.LeftButton!=MouseButtonState.Pressed || TimelineClip is not { } clip || !_trackCanvases.TryGetValue(_dragKeyProperty,out var canvas)) return;
        var requested=TimeFromSurfacePoint(canvas,e.GetPosition(canvas),clip)-_dragKeyOriginalTime; _dragKeyDelta=ClampSelectedDelta(clip,requested); _dragKeyPreviewTime=_dragKeyOriginalTime+_dragKeyDelta; PositionSelectedKeyPreviews(clip,_dragKeyDelta); _selectedKeyTime=_dragKeyPreviewTime;
    }
    private void TimelineKey_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragKeyButton is null) return; _dragKeyButton.ReleaseMouseCapture(); _dragKeyButton=null;
        if (Selected is { } item && TimelineClip is { } clip && _timelineEditor is not null && _timelineEditor.MoveKeyframes(item.Id,clip.Id,_keyframeSelection.Ids.ToArray(),_dragKeyDelta)) { SetDirty(true); ApplyTimelinePreview(); UpdateCommandStates(); }
        _selectedKeyTime=_dragKeyPreviewTime; RefreshTimeline(); e.Handled=true;
    }

    private void TimelineTrackEmpty_MouseDown(object sender, MouseButtonEventArgs e) { if (ReferenceEquals(e.OriginalSource,sender) && sender is Canvas canvas && TimelineClip is { } clip) { SeekTo(TimeFromSurfacePoint(canvas,e.GetPosition(canvas),clip)); e.Handled=true; } }
    private void ClearTimelineKeySelection() { _keyframeSelection.Clear(); _selectedKeyProperty=null; _selectedKeyTime=null; RefreshKeySelectionVisuals(); }
    private void RefreshKeySelectionVisuals() { foreach (var button in _trackCanvases.Values.SelectMany(canvas=>canvas.Children.OfType<WpfButton>())) if (button.Tag is TimelineKeyTag tag) { var selected=_keyframeSelection.Contains(tag.Id); button.Foreground=selected?Brushes.White:Brushes.Gold; button.Background=selected?Brushes.DarkOrange:Brushes.Transparent; } }
    private double ClampSelectedDelta(AnimationClip clip,double requested) { var times=clip.Tracks.SelectMany(track=>track.Keyframes).Where(key=>_keyframeSelection.Contains(key.Id)).Select(key=>key.Time).ToList(); if (times.Count==0) return 0; var snapped=AnimationTimelineEditor.SnapDelta(requested); return AnimationTimelineEditor.SnapDelta(Math.Clamp(snapped,-times.Min(),clip.Duration-times.Max())); }
    private void PositionSelectedKeyPreviews(AnimationClip clip,double delta) { foreach (var canvas in _trackCanvases.Values) foreach (var button in canvas.Children.OfType<WpfButton>()) if (button.Tag is TimelineKeyTag tag && _keyframeSelection.Contains(tag.Id)) Canvas.SetLeft(button,TimeToX(Math.Clamp(tag.Time+delta,0,clip.Duration),clip.Duration,canvas.ActualWidth)-9); }

    private void UpdateTimelinePlayback()
    {
        if (!_timelinePlayer.IsPlaying) return; var now=Stopwatch.GetTimestamp(); if (_timelineTimestamp==0) _timelineTimestamp=now; var delta=(now-_timelineTimestamp)/(double)Stopwatch.Frequency; _timelineTimestamp=now; _timelinePlayer.Update(delta); ApplyTimelinePreview();
    }
    private void ApplyTimelinePreview()
    {
        if (_timelinePlayer.CurrentClip is null) { ClearAnimationPreview(); return; }
        var activeTargets=_project.Scene.Objects.Where(item=>PreviewClip(item) is { } clip && clip.Tracks.Any(track=>(track.TargetObjectId==item.Id || track.TargetObjectId==Guid.Empty) && track.Keyframes.Count>0)).Select(item=>item.Id).ToHashSet();
        foreach (var staleId in _previewedObjectIds.Except(activeTargets).ToList()) if (_project.Scene.Objects.FirstOrDefault(item=>item.Id==staleId) is { } stale) UpdateObjectVisual(stale,EvaluatedTransform.FromBase(AnimationBaseTransform(stale)));
        foreach (var targetId in activeTargets)
        {
            var item=_project.Scene.Objects.FirstOrDefault(candidate => candidate.Id==targetId); if (item is null) continue;
            var clip=PreviewClip(item)!; var value=AnimationEvaluator.EvaluateTransform(clip,_timelinePlayer.CurrentTime,item,AnimationBaseTransform(item)); UpdateObjectVisual(item,value); if (item.Id==_selectedId) RefreshAnimatedInspector(value);
        }
        _previewedObjectIds.Clear(); _previewedObjectIds.UnionWith(activeTargets); _animationPreviewActive=activeTargets.Count>0;
        if (Selected is { } selectedItem && !activeTargets.Contains(selectedItem.Id)) RefreshAnimatedInspector(EvaluatedTransform.FromBase(AnimationBaseTransform(selectedItem)));
        UpdateTimelinePosition();
    }
    private void ClearAnimationPreview()
    {
        foreach (var id in _previewedObjectIds.ToList()) if (_project.Scene.Objects.FirstOrDefault(item=>item.Id==id) is { } item) UpdateObjectVisual(item,EvaluatedTransform.FromBase(AnimationBaseTransform(item)));
        _previewedObjectIds.Clear(); _animationPreviewActive=false; if (Selected is { } selected) RefreshAnimatedInspector(EvaluatedTransform.FromBase(AnimationBaseTransform(selected))); UpdateTimelinePosition();
    }
    private static MawgliWallpaper.Core.Transform AnimationBaseTransform(GameObject item) => item.GetComponent<AnimationComponent>() is { HasBaseTransform:true } animation ? animation.BaseTransform : item.Transform;
    private EvaluatedTransform SelectionDisplayedTransform(GameObject item) => _animationPreviewActive && PreviewClip(item) is { } clip && clip.Tracks.Any(track=>(track.TargetObjectId==Guid.Empty || track.TargetObjectId==item.Id) && track.Keyframes.Count>0) ? AnimationEvaluator.EvaluateTransform(clip,_timelinePlayer.CurrentTime,item,AnimationBaseTransform(item)) : EvaluatedTransform.FromBase(AnimationBaseTransform(item));
    private void EndAnimationPreviewForEditing() { if (Selected is not { } selected || PreviewClip(selected) is null) return; _timelinePlayer.Pause(); ClearAnimationPreview(); }
    private static void SynchronizeAnimationBase(GameObject item)
    {
        if (item.GetComponent<AnimationComponent>() is not { HasBaseTransform:true } animation) return;
        animation.BaseTransform.Position=item.Transform.Position; animation.BaseTransform.Size=item.Transform.Size; animation.BaseTransform.Scale=item.Transform.Scale; animation.BaseTransform.Rotation=item.Transform.Rotation; animation.BaseTransform.Opacity=item.Transform.Opacity;
    }
    private void UpdateTimelinePosition()
    {
        var clip=TimelineClip; var duration=clip?.Duration ?? 0; TimelineTimeText.Text=$"{_timelinePlayer.CurrentTime:0.000} s / {duration:0.000} s";
        foreach (var line in _playheadLines) { var canvas=line.Parent as Canvas; if (canvas is null) continue; var x=TimeToX(_timelinePlayer.CurrentTime,duration,canvas.ActualWidth); line.X1=line.X2=x; }
    }
    private void RefreshAnimatedInspector(EvaluatedTransform value)
    {
        _updatingInspector=true; Xbox.Text=F(value.Position.X); Ybox.Text=F(value.Position.Y); ScaleXbox.Text=F(value.Scale.X); ScaleYbox.Text=F(value.Scale.Y); RotationBox.Text=F(value.Rotation); OpacityBox.Text=F(value.Opacity*100); _updatingInspector=false;
    }
    private static AnimationProperty? PropertyForInspectorTag(string? tag) => tag switch { "X"=>AnimationProperty.PositionX, "Y"=>AnimationProperty.PositionY, "ScaleX"=>AnimationProperty.ScaleX, "ScaleY"=>AnimationProperty.ScaleY, "Rotation"=>AnimationProperty.Rotation, "Opacity"=>AnimationProperty.Opacity, _=>null };
    private bool TryCommitSelectedKeyframe(WpfTextBox box, GameObject item, float entered)
    {
        var property=PropertyForInspectorTag(box.Tag as string); var matches=property==_selectedKeyProperty || _selectedKeyProperty==AnimationProperty.Position && property is AnimationProperty.PositionX or AnimationProperty.PositionY || _selectedKeyProperty==AnimationProperty.Scale && property is AnimationProperty.ScaleX or AnimationProperty.ScaleY; if (property is null || !matches || _selectedKeyTime is not { } time || TimelineClip is not { } clip || _timelineEditor is null) return false;
        var value=property==AnimationProperty.Opacity ? Math.Clamp(entered/100,0,1) : entered; if (_timelineEditor.ChangeKeyframeValue(item.Id,clip.Id,property.Value,time,value)) { SetDirty(true); _timelinePlayer.Seek(time); ApplyTimelinePreview(); RefreshTimeline(); UpdateCommandStates(); } return true;
    }
    private sealed record TimelineKeyTag(Guid Id,AnimationProperty Property,double Time);
}
