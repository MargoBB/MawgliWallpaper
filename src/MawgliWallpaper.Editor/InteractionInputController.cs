using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public enum PointerButton { Left, Right, Middle }
public readonly record struct InteractionDispatch(Guid ObjectId, InteractionEventType EventType);

public sealed class InteractionInputController
{
    private Guid? _hovered;
    private Guid? _pressed;
    private double _downX;
    private double _downY;
    private bool _dragged;
    public double DragThreshold { get; set; } = 4;

    public IReadOnlyList<InteractionDispatch> Move(Guid? hit, double x, double y, bool leftPressed)
    {
        var result = new List<InteractionDispatch>(3);
        if (_hovered != hit)
        {
            if (_hovered is Guid previous) result.Add(new(previous, InteractionEventType.MouseLeave));
            _hovered = hit;
            if (hit is Guid current) result.Add(new(current, InteractionEventType.MouseEnter));
        }
        if (hit is Guid target) result.Add(new(target, InteractionEventType.MouseMove));
        if (leftPressed && _pressed is not null && (Math.Abs(x - _downX) >= DragThreshold || Math.Abs(y - _downY) >= DragThreshold)) _dragged = true;
        return result;
    }

    public IReadOnlyList<InteractionDispatch> Down(Guid? hit, PointerButton button, double x, double y)
    {
        if (hit is not Guid id) return [];
        if (button == PointerButton.Left)
        {
            _pressed = id; _downX = x; _downY = y; _dragged = false;
            return [new(id, InteractionEventType.LeftMouseDown)];
        }
        return [new(id, button == PointerButton.Right ? InteractionEventType.RightClick : InteractionEventType.MiddleClick)];
    }

    public IReadOnlyList<InteractionDispatch> Up(Guid? hit, PointerButton button)
    {
        if (button != PointerButton.Left) return [];
        var result = new List<InteractionDispatch>(2);
        if (_pressed is Guid pressed) result.Add(new(pressed, InteractionEventType.LeftMouseUp));
        if (!_dragged && hit is Guid current && current == _pressed) result.Add(new(current, InteractionEventType.LeftClick));
        _pressed = null; _dragged = false;
        return result;
    }

    public void Reset() { _hovered = null; _pressed = null; _dragged = false; }
}

public static class SceneHitTester
{
    public static GameObject? Topmost(Scene scene, Vector2 point, Func<GameObject, EvaluatedTransform>? evaluated = null)
    {
        for (var index = scene.Objects.Count - 1; index >= 0; index--)
        {
            var item = scene.Objects[index];
            if (!item.Enabled || item.Transform.Opacity <= 0) continue;
            var transform = evaluated?.Invoke(item) ?? EvaluatedTransform.FromBase(item.Transform);
            if (transform.Opacity <= 0) continue;
            var center = new Vector2(transform.Position.X + transform.Size.X / 2, transform.Position.Y + transform.Size.Y / 2);
            var radians = -transform.Rotation * MathF.PI / 180;
            var dx = point.X - center.X; var dy = point.Y - center.Y;
            var localX = dx * MathF.Cos(radians) - dy * MathF.Sin(radians);
            var localY = dx * MathF.Sin(radians) + dy * MathF.Cos(radians);
            if (Math.Abs(localX) <= Math.Abs(transform.Size.X * transform.Scale.X) / 2 && Math.Abs(localY) <= Math.Abs(transform.Size.Y * transform.Scale.Y) / 2) return item;
        }
        return null;
    }
}

public readonly record struct InteractionActionResult(bool Handled, EvaluatedTransform? VisualTransform = null);

public static class InteractionActionExecutor
{
    public static InteractionActionResult Execute(InteractionBinding binding, GameObject item, AnimationClip? clip, AnimationPlayer player, EvaluatedTransform displayed)
    {
        if (!binding.Enabled || binding.Action == InteractionActionType.None) return new(false);
        switch (binding.Action)
        {
            case InteractionActionType.PlayAnimation:
                if (clip is null) return new(false); Select(player, clip); player.Seek(0); player.Play(); return new(true);
            case InteractionActionType.StopAnimation:
            case InteractionActionType.ResetAnimation:
                if (clip is null) return new(false); Select(player, clip); player.Stop(); player.Seek(0); return new(true);
            case InteractionActionType.ToggleAnimation:
                if (clip is null) return new(false); Select(player, clip); if (player.IsPlaying) player.Pause(); else player.Play(); return new(true);
            case InteractionActionType.SetAnimationTime:
                if (clip is null) return new(false); Select(player, clip); player.Seek(binding.Value); return new(true);
            case InteractionActionType.Move:
                return new(true, displayed with { Position = new(displayed.Position.X + (float)binding.Value, displayed.Position.Y + (float)binding.ValueY) });
            case InteractionActionType.Rotate:
                return new(true, displayed with { Rotation = displayed.Rotation + (float)binding.Value });
            case InteractionActionType.Scale:
                return new(true, displayed with { Scale = new(displayed.Scale.X * (float)binding.Value, displayed.Scale.Y * (float)(binding.ValueY == 0 ? binding.Value : binding.ValueY)) });
            case InteractionActionType.SetOpacity:
                return new(true, displayed with { Opacity = (float)Math.Clamp(binding.Value, 0, 1) });
            default:
                return new(false);
        }
    }

    private static void Select(AnimationPlayer player, AnimationClip clip)
    {
        if (!ReferenceEquals(player.CurrentClip, clip)) player.SwitchClip(clip);
    }
}
