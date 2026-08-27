using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public sealed class AnimationTimelineEditor(SceneEditor sceneEditor)
{
    public const double DefaultDuration = 5;
    public const double TimeSnap = .01;

    public AnimationClip? ActiveClip(GameObject item)
    {
        var component = item.GetComponent<AnimationComponent>();
        return component?.Clips.FirstOrDefault(x => x.Id == component.ActiveClipId) ?? component?.Clips.FirstOrDefault();
    }

    public AnimationClip? CreateClip(Guid objectId, string name = "Animation", double duration = DefaultDuration)
    {
        Guid clipId = Guid.NewGuid();
        if (!sceneEditor.UpdateObject(objectId, item => { var component = item.GetComponent<AnimationComponent>(); if (component is null) { component = new AnimationComponent(); item.Components.Add(component); } EnsureBaseTransform(component,item); var clip = new AnimationClip { Id = clipId, Name = name, Duration = Math.Max(.1, duration) }; component.Clips.Add(clip); component.ActiveClipId = clip.Id; })) return null;
        return sceneEditor.Scene.Objects.First(x => x.Id == objectId).GetComponent<AnimationComponent>()!.Clips.First(x => x.Id == clipId);
    }

    public bool SelectClip(Guid objectId, Guid clipId) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component => { if (component.Clips.Any(x => x.Id == clipId)) component.ActiveClipId = clipId; });
    public bool RenameClip(Guid objectId, Guid clipId, string name) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component => { var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); if (clip is not null && !string.IsNullOrWhiteSpace(name)) clip.Name = name.Trim(); });
    public bool DeleteClip(Guid objectId, Guid clipId) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component => { component.Clips.RemoveAll(x => x.Id == clipId); if (component.ActiveClipId == clipId) component.ActiveClipId = component.Clips.FirstOrDefault()?.Id ?? Guid.Empty; });
    public bool SetDuration(Guid objectId, Guid clipId, double duration) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); if (clip is null) return; clip.Duration = Math.Max(.1, duration);
        foreach (var track in clip.Tracks)
        {
            foreach (var key in track.Keyframes) key.Time = Math.Min(key.Time, clip.Duration);
            foreach (var group in track.Keyframes.GroupBy(x => x.Time).Where(x => x.Count() > 1).ToList()) foreach (var duplicate in group.Skip(1).ToList()) track.Keyframes.Remove(duplicate);
            track.Keyframes.Sort((left,right) => left.Time.CompareTo(right.Time));
        }
    });
    public bool SetLoop(Guid objectId, Guid clipId, bool loop) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component => { var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); if (clip is not null) clip.Loop = loop; });

    public bool AddOrUpdateKeyframe(Guid objectId, Guid clipId, AnimationProperty property, double time, double value)
        => AddOrUpdateKeyframes(objectId, clipId, time, new Dictionary<AnimationProperty,double> { [property]=value });

    public bool AddOrUpdateTransformKeyframe(Guid objectId, Guid clipId, AnimationProperty property, double time, GameObject item)
    {
        return sceneEditor.UpdateObject(objectId,target=>
        {
            var component=target.GetComponent<AnimationComponent>(); var clip=component?.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (component is null || clip is null) return; EnsureBaseTransform(component,target); time=Math.Min(Snap(time),clip.Duration);
            var track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==property && (candidate.TargetObjectId==Guid.Empty || candidate.TargetObjectId==objectId)); if (track is null) { track=new AnimationTrack { TargetObjectId=objectId,Property=property }; clip.Tracks.Add(track); }
            var key=track.Keyframes.FirstOrDefault(candidate=>SameTime(candidate.Time,time)); if (key is null) { key=new Keyframe { Time=time,Interpolation=InterpolationMode.Linear }; track.Keyframes.Add(key); }
            switch (property) { case AnimationProperty.Position: key.Value=target.Transform.Position.X; key.ValueY=target.Transform.Position.Y; break; case AnimationProperty.Scale: key.Value=target.Transform.Scale.X; key.ValueY=target.Transform.Scale.Y; break; default: key.Value=BasePropertyValue(target,property); key.ValueY=null; break; }
            track.Keyframes.Sort((left,right)=>left.Time.CompareTo(right.Time)); RestoreTransform(target.Transform,component.BaseTransform);
        });
    }

    private bool AddOrUpdateCompoundKeyframe(Guid objectId,Guid clipId,AnimationProperty property,double time,double x,double y) => sceneEditor.UpdateComponent<AnimationComponent>(objectId,component=>
    {
        var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null) return; time=Math.Min(Snap(time),clip.Duration); var track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==property && (candidate.TargetObjectId==Guid.Empty || candidate.TargetObjectId==objectId));
        if (track is null) { track=new AnimationTrack { TargetObjectId=objectId,Property=property }; clip.Tracks.Add(track); } var key=track.Keyframes.FirstOrDefault(candidate=>SameTime(candidate.Time,time)); if (key is null) track.Keyframes.Add(new Keyframe { Time=time,Value=x,ValueY=y,Interpolation=InterpolationMode.Linear }); else { key.Value=x; key.ValueY=y; } track.Keyframes.Sort((left,right)=>left.Time.CompareTo(right.Time));
    });

    private bool AddOrUpdateKeyframes(Guid objectId, Guid clipId, double time, IReadOnlyDictionary<AnimationProperty,double> values)
    {
        return sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
        {
            var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); if (clip is null) return; time = Math.Min(Snap(time), clip.Duration);
            foreach (var (property,value) in values)
            {
                var track = clip.Tracks.FirstOrDefault(x => x.Property == property && (x.TargetObjectId == Guid.Empty || x.TargetObjectId == objectId));
                if (track is null) { track = new AnimationTrack { TargetObjectId = objectId, Property = property }; clip.Tracks.Add(track); }
                var key = track.Keyframes.FirstOrDefault(x => SameTime(x.Time, time)); if (key is null) track.Keyframes.Add(new Keyframe { Time = time, Value = value, Interpolation = InterpolationMode.Linear }); else key.Value = value;
                track.Keyframes.Sort((left, right) => left.Time.CompareTo(right.Time));
            }
        });
    }

    public bool DeleteKeyframe(Guid objectId, Guid clipId, AnimationProperty property, double time) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); var track = clip?.Tracks.FirstOrDefault(x => x.Property == property); if (track is null) return; track.Keyframes.RemoveAll(x => SameTime(x.Time, time)); if (track.Keyframes.Count == 0) clip!.Tracks.Remove(track);
    });

    public bool DeleteKeyframes(Guid objectId, Guid clipId, IReadOnlyCollection<Guid> keyframeIds) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null || keyframeIds.Count==0) return; var ids=keyframeIds.ToHashSet();
        foreach (var track in clip.Tracks) track.Keyframes.RemoveAll(key=>ids.Contains(key.Id)); clip.Tracks.RemoveAll(track=>track.Keyframes.Count==0);
    });
    public bool DeleteTrack(Guid objectId,Guid clipId,AnimationProperty property) => sceneEditor.UpdateComponent<AnimationComponent>(objectId,component=> { var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is not null) clip.Tracks.RemoveAll(track=>track.Property==property); });

    public bool MoveKeyframes(Guid objectId, Guid clipId, IReadOnlyCollection<Guid> keyframeIds, double requestedDelta) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null || keyframeIds.Count==0) return; var ids=keyframeIds.ToHashSet(); var selected=clip.Tracks.SelectMany(track=>track.Keyframes).Where(key=>ids.Contains(key.Id)).ToList(); if (selected.Count==0) return;
        var delta=SnapDelta(requestedDelta); delta=Math.Clamp(delta,-selected.Min(key=>key.Time),clip.Duration-selected.Max(key=>key.Time)); delta=SnapDelta(delta); if (Math.Abs(delta)<.00001) return;
        foreach (var track in clip.Tracks)
        {
            var moving=track.Keyframes.Where(key=>ids.Contains(key.Id)).ToList(); if (moving.Count==0) continue; var destinations=moving.Select(key=>Snap(key.Time+delta)).ToHashSet(); track.Keyframes.RemoveAll(key=>!ids.Contains(key.Id) && destinations.Any(time=>SameTime(time,key.Time)));
            foreach (var key in moving) key.Time=Math.Clamp(Snap(key.Time+delta),0,clip.Duration); track.Keyframes.Sort((left,right)=>left.Time.CompareTo(right.Time));
        }
    });

    public KeyframeClipboard? CopyKeyframes(Guid objectId,Guid clipId,IReadOnlyCollection<Guid> keyframeIds)
    {
        var item=sceneEditor.Scene.Objects.FirstOrDefault(candidate=>candidate.Id==objectId); var clip=item?.GetComponent<AnimationComponent>()?.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null || keyframeIds.Count==0) return null; var ids=keyframeIds.ToHashSet();
        var selected=clip.Tracks.SelectMany(track=>track.Keyframes.Where(key=>ids.Contains(key.Id)).Select(key=>(track.Property,key))).OrderBy(pair=>pair.key.Time).ToList(); if (selected.Count==0) return null; var origin=selected.Min(pair=>pair.key.Time);
        return new KeyframeClipboard(selected.Select(pair=>new CopiedKeyframe(pair.Property,pair.key.Time-origin,pair.key.Value,pair.key.ValueY,pair.key.Interpolation)).ToList());
    }

    public IReadOnlyList<Guid> PasteKeyframes(Guid objectId,Guid clipId,KeyframeClipboard clipboard,double requestedStart)
    {
        var created=new List<Guid>(); if (clipboard.Keys.Count==0) return created; sceneEditor.UpdateComponent<AnimationComponent>(objectId,component=>
        {
            var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null) return; var start=FindAvailableStart(clip,clipboard,requestedStart); if (start is null) return;
            foreach (var copied in clipboard.Keys)
            {
                var track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==copied.Property && (candidate.TargetObjectId==Guid.Empty || candidate.TargetObjectId==objectId)); if (track is null) { track=new AnimationTrack { TargetObjectId=objectId,Property=copied.Property }; clip.Tracks.Add(track); }
                var key=new Keyframe { Id=Guid.NewGuid(),Time=Snap(start.Value+copied.RelativeTime),Value=copied.Value,ValueY=copied.ValueY,Interpolation=copied.Interpolation }; track.Keyframes.Add(key); track.Keyframes.Sort((left,right)=>left.Time.CompareTo(right.Time)); created.Add(key.Id);
            }
        }); return created;
    }

    public IReadOnlyList<Guid> DuplicateKeyframes(Guid objectId,Guid clipId,IReadOnlyCollection<Guid> keyframeIds,double offset=.5)
    {
        var clipboard=CopyKeyframes(objectId,clipId,keyframeIds); if (clipboard is null) return Array.Empty<Guid>(); var item=sceneEditor.Scene.Objects.First(candidate=>candidate.Id==objectId); var clip=item.GetComponent<AnimationComponent>()!.Clips.First(candidate=>candidate.Id==clipId); var selectedTimes=clip.Tracks.SelectMany(track=>track.Keyframes).Where(key=>keyframeIds.Contains(key.Id)).Select(key=>key.Time).ToList(); return PasteKeyframes(objectId,clipId,clipboard,selectedTimes.Min()+offset);
    }

    private static double? FindAvailableStart(AnimationClip clip,KeyframeClipboard clipboard,double requestedStart)
    {
        var maximumOffset=clipboard.Keys.Max(key=>key.RelativeTime); var candidate=Math.Clamp(Snap(requestedStart),0,Math.Max(0,clip.Duration-maximumOffset));
        for (var attempts=0;attempts<=Math.Ceiling(clip.Duration/TimeSnap);attempts++,candidate=Snap(candidate+TimeSnap))
        {
            if (candidate+maximumOffset>clip.Duration+.00001) break;
            var occupied=clipboard.Keys.Any(copied=>clip.Tracks.Where(track=>track.Property==copied.Property).SelectMany(track=>track.Keyframes).Any(key=>SameTime(key.Time,candidate+copied.RelativeTime))); if (!occupied) return candidate;
        }
        return null;
    }

    public bool MoveKeyframe(Guid objectId, Guid clipId, AnimationProperty property, double oldTime, double newTime) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip = component.Clips.FirstOrDefault(x => x.Id == clipId); var track = clip?.Tracks.FirstOrDefault(x => x.Property == property); var moving = track?.Keyframes.FirstOrDefault(x => SameTime(x.Time, oldTime)); if (track is null || moving is null || clip is null) return; newTime = Math.Min(Snap(newTime), clip.Duration); var duplicate = track.Keyframes.FirstOrDefault(x => !ReferenceEquals(x, moving) && SameTime(x.Time, newTime)); if (duplicate is not null) { duplicate.Value = moving.Value; duplicate.Interpolation = moving.Interpolation; track.Keyframes.Remove(moving); } else moving.Time = newTime; track.Keyframes.Sort((left, right) => left.Time.CompareTo(right.Time));
    });

    public bool ChangeKeyframeValue(Guid objectId, Guid clipId, AnimationProperty property, double time, double value) => sceneEditor.UpdateComponent<AnimationComponent>(objectId, component =>
    {
        var clip=component.Clips.FirstOrDefault(candidate=>candidate.Id==clipId); if (clip is null) return; var track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==property);
        if (track is null && property is AnimationProperty.PositionX or AnimationProperty.PositionY) track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==AnimationProperty.Position);
        if (track is null && property is AnimationProperty.ScaleX or AnimationProperty.ScaleY) track=clip.Tracks.FirstOrDefault(candidate=>candidate.Property==AnimationProperty.Scale);
        var key=track?.Keyframes.FirstOrDefault(candidate=>SameTime(candidate.Time,time)); if (key is null) return; if (track!.Property is AnimationProperty.Position or AnimationProperty.Scale && property is AnimationProperty.PositionY or AnimationProperty.ScaleY) key.ValueY=value; else key.Value=value;
    });
    public static double BasePropertyValue(GameObject item, AnimationProperty property) => property switch
    {
        AnimationProperty.PositionX => item.Transform.Position.X,
        AnimationProperty.PositionY => item.Transform.Position.Y,
        AnimationProperty.Position => throw new ArgumentException("Compound Position requires both coordinates.",nameof(property)),
        AnimationProperty.ScaleX => item.Transform.Scale.X,
        AnimationProperty.ScaleY => item.Transform.Scale.Y,
        AnimationProperty.Scale => throw new ArgumentException("Compound Scale requires both coordinates.",nameof(property)),
        AnimationProperty.Rotation => item.Transform.Rotation,
        AnimationProperty.Opacity => item.Transform.Opacity,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "Unsupported Timeline property.")
    };
    public static double Snap(double time) => Math.Max(0, Math.Round(time / TimeSnap, MidpointRounding.AwayFromZero) * TimeSnap);
    public static double SnapDelta(double delta) => Math.Round(delta / TimeSnap, MidpointRounding.AwayFromZero) * TimeSnap;
    private static bool SameTime(double left, double right) => Math.Abs(left - right) < .00001;
    private static void EnsureBaseTransform(AnimationComponent component,GameObject item) { if (component.HasBaseTransform) return; RestoreTransform(component.BaseTransform,item.Transform); component.HasBaseTransform=true; }
    private static void RestoreTransform(Transform destination,Transform source) { destination.Position=source.Position; destination.Size=source.Size; destination.Scale=source.Scale; destination.Rotation=source.Rotation; destination.Opacity=source.Opacity; }
}

public sealed record CopiedKeyframe(AnimationProperty Property,double RelativeTime,double Value,double? ValueY,InterpolationMode Interpolation);
public sealed record KeyframeClipboard(IReadOnlyList<CopiedKeyframe> Keys);

public static class TimelineCoordinateMapper
{
    public static double ToTime(double rulerX,double duration,double rulerWidth) => Math.Clamp(rulerX/Math.Max(1,rulerWidth),0,1)*Math.Max(0,duration);
}

public sealed class KeyframeSelection
{
    private readonly HashSet<Guid> _ids=[];
    public IReadOnlySet<Guid> Ids => _ids;
    public bool Contains(Guid id) => _ids.Contains(id);
    public void Click(Guid id, bool control)
    {
        if (!control) { _ids.Clear(); _ids.Add(id); return; }
        if (!_ids.Add(id)) _ids.Remove(id);
    }
    public void Clear() => _ids.Clear();
    public void Retain(IEnumerable<Guid> existing) => _ids.IntersectWith(existing);
}
