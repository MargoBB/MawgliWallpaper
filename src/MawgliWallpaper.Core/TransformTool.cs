namespace MawgliWallpaper.Core;

public enum TransformOperation { Move, TopLeft, TopRight, BottomLeft, BottomRight, Rotate }
[Flags] public enum TransformModifiers { None = 0, Alt = 1, Control = 2 }

public sealed class TransformTool
{
    private enum AspectDriver { Horizontal, Vertical }
    public const float RotationSnapEnterThreshold = 5f;
    public const float RotationSnapReleaseThreshold = 8f;
    public const float MinimumSize = 1f;
    private GameObject? _selected;
    private TransformOperation _operation;
    private Vector2 _pointerStart;
    private Transform _start = new();
    private float? _snappedAngle;
    private AspectDriver? _aspectDriver;
    public GameObject? SelectedObject => _selected;
    public bool IsActive => _selected is not null;
    public bool IsRotationSnapped => _snappedAngle.HasValue;
    public float? RotationSnapTarget => _snappedAngle;

    public void Begin(GameObject selected, TransformOperation operation, Vector2 scenePointer)
    {
        _selected = selected; _operation = operation; _pointerStart = scenePointer; _start = Copy(selected.Transform); _snappedAngle = null; _aspectDriver = null;
    }

    public void Update(Vector2 scenePointer, TransformModifiers modifiers = TransformModifiers.None)
    {
        if (_selected is null) return;
        if (_operation == TransformOperation.Rotate) { UpdateRotation(scenePointer); return; }
        var delta = new Vector2(scenePointer.X - _pointerStart.X, scenePointer.Y - _pointerStart.Y);
        if (_operation == TransformOperation.Move) { _selected.Transform.Position = new(_start.Position.X + delta.X, _start.Position.Y + delta.Y); return; }
        UpdateResize(Rotate(delta, -_start.Rotation), modifiers);
    }

    public void End() { _selected = null; _snappedAngle = null; _aspectDriver = null; }

    private void UpdateRotation(Vector2 pointer)
    {
        var center = Center(_start); var startAngle = MathF.Atan2(_pointerStart.Y - center.Y, _pointerStart.X - center.X); var angle = MathF.Atan2(pointer.Y - center.Y, pointer.X - center.X);
        var raw = _start.Rotation + (angle - startAngle) * 180 / MathF.PI;
        if (_snappedAngle is float snapped)
        {
            if (MathF.Abs(raw - snapped) <= RotationSnapReleaseThreshold) { _selected!.Transform.Rotation = snapped; return; }
            _snappedAngle = null; _selected!.Transform.Rotation = raw; return;
        }
        var target = MathF.Round(raw / 90f) * 90f;
        if (MathF.Abs(raw - target) <= RotationSnapEnterThreshold) { _snappedAngle = target; _selected!.Transform.Rotation = target; }
        else _selected!.Transform.Rotation = raw;
    }

    private void UpdateResize(Vector2 localDelta, TransformModifiers modifiers)
    {
        var left = _operation is TransformOperation.TopLeft or TransformOperation.BottomLeft; var top = _operation is TransformOperation.TopLeft or TransformOperation.TopRight;
        var sx = left ? -1f : 1f; var sy = top ? -1f : 1f; var fromCenter = modifiers.HasFlag(TransformModifiers.Alt); var free = modifiers.HasFlag(TransformModifiers.Control); var factor = fromCenter ? 2f : 1f;
        var candidateWidth = _start.Size.X + sx * localDelta.X * factor; var candidateHeight = _start.Size.Y + sy * localDelta.Y * factor;
        float width, height;
        if (free) { width = Math.Max(MinimumSize, candidateWidth); height = Math.Max(MinimumSize, candidateHeight); }
        else
        {
            var horizontalChange = MathF.Abs(localDelta.X) / Math.Max(MinimumSize, _start.Size.X); var verticalChange = MathF.Abs(localDelta.Y) / Math.Max(MinimumSize, _start.Size.Y);
            if (_aspectDriver is null && Math.Max(horizontalChange, verticalChange) > 0.0001f) _aspectDriver = horizontalChange >= verticalChange ? AspectDriver.Horizontal : AspectDriver.Vertical;
            var scale = _aspectDriver == AspectDriver.Vertical ? candidateHeight / Math.Max(MinimumSize, _start.Size.Y) : candidateWidth / Math.Max(MinimumSize, _start.Size.X);
            var minimumScale = Math.Max(MinimumSize / Math.Max(MinimumSize, _start.Size.X), MinimumSize / Math.Max(MinimumSize, _start.Size.Y)); scale = Math.Max(minimumScale, scale);
            width = Math.Max(MinimumSize, _start.Size.X * scale); height = Math.Max(MinimumSize, _start.Size.Y * scale);
        }
        var center = Center(_start);
        if (!fromCenter)
        {
            var fixedCorner = Add(center, Rotate(new Vector2(-sx * _start.Size.X / 2, -sy * _start.Size.Y / 2), _start.Rotation));
            center = Subtract(fixedCorner, Rotate(new Vector2(-sx * width / 2, -sy * height / 2), _start.Rotation));
        }
        _selected!.Transform.Size = new(width, height); _selected.Transform.Position = new(center.X - width / 2, center.Y - height / 2);
    }

    private static Vector2 Center(Transform value) => new(value.Position.X + value.Size.X / 2, value.Position.Y + value.Size.Y / 2);
    private static Vector2 Rotate(Vector2 value, float degrees) { var radians = degrees * MathF.PI / 180; return new(value.X * MathF.Cos(radians) - value.Y * MathF.Sin(radians), value.X * MathF.Sin(radians) + value.Y * MathF.Cos(radians)); }
    private static Vector2 Add(Vector2 left, Vector2 right) => new(left.X + right.X, left.Y + right.Y);
    private static Vector2 Subtract(Vector2 left, Vector2 right) => new(left.X - right.X, left.Y - right.Y);
    private static Transform Copy(Transform source) => new() { Position = source.Position, Size = source.Size, Scale = source.Scale, Rotation = source.Rotation, Opacity = source.Opacity };
}
