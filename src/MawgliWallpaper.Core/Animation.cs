namespace MawgliWallpaper.Core;

public enum AnimationProperty { Position, PositionX, PositionY, Scale, ScaleX, ScaleY, Rotation, Opacity }
public enum InterpolationMode { Step, Linear }

public sealed class Keyframe
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public double Time { get; set; }
    public double Value { get; set; }
    public double? ValueY { get; set; }
    public InterpolationMode Interpolation { get; set; } = InterpolationMode.Linear;
}

public sealed class AnimationTrack
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TargetObjectId { get; set; }
    public AnimationProperty Property { get; set; }
    public List<Keyframe> Keyframes { get; set; } = [];
}

public sealed class AnimationClip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Animation";
    public double Duration { get; set; }
    public bool Loop { get; set; }
    public List<AnimationTrack> Tracks { get; set; } = [];
}

public readonly record struct AnimationValue(Guid TargetObjectId, AnimationProperty Property, double Value);
public readonly record struct EvaluatedTransform(Vector2 Position, Vector2 Size, Vector2 Scale, float Rotation, float Opacity)
{
    public static EvaluatedTransform FromBase(Transform value) => new(value.Position, value.Size, value.Scale, value.Rotation, value.Opacity);
}

public static class AnimationEvaluator
{
    public static double EvaluateTrack(AnimationTrack track, double time)
        => EvaluateCoordinate(track,time,key=>key.Value);

    public static Vector2 EvaluateTrackVector(AnimationTrack track,double time)
        => new((float)EvaluateCoordinate(track,time,key=>key.Value),(float)EvaluateCoordinate(track,time,key=>key.ValueY ?? key.Value));

    private static double EvaluateCoordinate(AnimationTrack track,double time,Func<Keyframe,double> value)
    {
        if (track.Keyframes.Count == 0) return 0;
        Keyframe? previous = null, next = null;
        for (var index = 0; index < track.Keyframes.Count; index++)
        {
            var key = track.Keyframes[index];
            if (key.Time <= time && (previous is null || key.Time > previous.Time)) previous = key;
            if (key.Time >= time && (next is null || key.Time < next.Time)) next = key;
        }
        if (previous is null) return value(next!);
        if (next is null || ReferenceEquals(previous, next) || next.Time <= previous.Time) return value(previous);
        if (previous.Interpolation == InterpolationMode.Step) return value(previous);
        var amount = Math.Clamp((time - previous.Time) / (next.Time - previous.Time), 0, 1);
        var from=value(previous); return from + (value(next) - from) * amount;
    }

    public static int Evaluate(AnimationClip clip, double time, Span<AnimationValue> destination)
    {
        var count = Math.Min(clip.Tracks.Count, destination.Length);
        for (var index = 0; index < count; index++) { var track = clip.Tracks[index]; destination[index] = new(track.TargetObjectId, track.Property, EvaluateTrack(track, time)); }
        return count;
    }

    public static AnimationValue[] Evaluate(AnimationClip clip, double time) { var result = new AnimationValue[clip.Tracks.Count]; Evaluate(clip, time, result); return result; }

    public static EvaluatedTransform EvaluateTransform(AnimationClip clip, double time, GameObject target)
        => EvaluateTransform(clip,time,target,target.Transform);

    public static EvaluatedTransform EvaluateTransform(AnimationClip clip,double time,GameObject target,Transform baseTransform)
    {
        var value = EvaluatedTransform.FromBase(baseTransform);
        for (var index = 0; index < clip.Tracks.Count; index++)
        {
            var track = clip.Tracks[index]; if (track.TargetObjectId != Guid.Empty && track.TargetObjectId != target.Id || track.Keyframes.Count == 0) continue;
            if (track.Property==AnimationProperty.Position) value=value with { Position=EvaluateTrackVector(track,time) };
            else if (track.Property==AnimationProperty.Scale) value=value with { Scale=EvaluateTrackVector(track,time) };
            else value = Apply(value, track.Property, (float)EvaluateTrack(track, time));
        }
        return value;
    }

    private static EvaluatedTransform Apply(EvaluatedTransform value, AnimationProperty property, float animated) => property switch
    {
        AnimationProperty.Position => value,
        AnimationProperty.PositionX => value with { Position = new(animated, value.Position.Y) },
        AnimationProperty.PositionY => value with { Position = new(value.Position.X, animated) },
        AnimationProperty.Scale => value,
        AnimationProperty.ScaleX => value with { Scale = new(animated, value.Scale.Y) },
        AnimationProperty.ScaleY => value with { Scale = new(value.Scale.X, animated) },
        AnimationProperty.Rotation => value with { Rotation = animated },
        AnimationProperty.Opacity => value with { Opacity = Math.Clamp(animated, 0, 1) },
        _ => value
    };
}

public sealed class AnimationPlayer
{
    private bool _hasEffectiveValue;
    public AnimationClip? CurrentClip { get; private set; }
    public double CurrentTime { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool Loop => CurrentClip?.Loop == true;
    public AnimationPlayer() { }
    public AnimationPlayer(AnimationClip clip) => SetClip(clip);
    public void SetClip(AnimationClip? clip) { CurrentClip = clip; CurrentTime = 0; IsPlaying = false; _hasEffectiveValue = clip is not null; }
    public void SwitchClip(AnimationClip clip) { CurrentClip=clip; _hasEffectiveValue=true; }
    public void Play(AnimationClip clip) { if (!ReferenceEquals(CurrentClip, clip)) SetClip(clip); Play(); }
    public void Play() { if (CurrentClip is null) return; if (!CurrentClip.Loop && CurrentTime >= Math.Max(0, CurrentClip.Duration)) CurrentTime = 0; IsPlaying = true; _hasEffectiveValue = true; }
    public void Pause() => IsPlaying = false;
    public void Stop() { IsPlaying = false; CurrentTime = 0; _hasEffectiveValue = false; }
    public void Seek(double time) { if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time)); CurrentTime = Math.Clamp(time, 0, Math.Max(0, CurrentClip?.Duration ?? 0)); _hasEffectiveValue = CurrentClip is not null; }
    public void Update(double deltaTime)
    {
        if (!double.IsFinite(deltaTime) || deltaTime < 0) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (!IsPlaying || CurrentClip is null) return; var duration = Math.Max(0, CurrentClip.Duration);
        if (duration == 0) { CurrentTime = 0; IsPlaying = false; return; }
        var next = CurrentTime + deltaTime;
        if (CurrentClip.Loop) CurrentTime = next % duration;
        else if (next >= duration) { CurrentTime = duration; IsPlaying = false; }
        else CurrentTime = next;
    }
    public EvaluatedTransform Evaluate(GameObject target,Transform? baseTransform=null) => CurrentClip is null || !_hasEffectiveValue ? EvaluatedTransform.FromBase(baseTransform ?? target.Transform) : AnimationEvaluator.EvaluateTransform(CurrentClip, CurrentTime, target,baseTransform ?? target.Transform);
}
