namespace MawgliWallpaper.Core;

public enum TransformOperation { Move, TopLeft, TopRight, BottomLeft, BottomRight, Rotate }

public sealed class TransformTool
{
    private GameObject? _selected;
    private TransformOperation _operation;
    private Vector2 _pointerStart;
    private Transform _start = new();

    public GameObject? SelectedObject => _selected;
    public bool IsActive => _selected is not null;

    public void Begin(GameObject selected, TransformOperation operation, Vector2 scenePointer)
    {
        _selected = selected; _operation = operation; _pointerStart = scenePointer; _start = Copy(selected.Transform);
    }

    public void Update(Vector2 scenePointer)
    {
        if (_selected is null) return;
        var transform = _selected.Transform;
        if (_operation == TransformOperation.Rotate)
        {
            var center = new Vector2(_start.Position.X + _start.Size.X / 2, _start.Position.Y + _start.Size.Y / 2);
            var startAngle = MathF.Atan2(_pointerStart.Y - center.Y, _pointerStart.X - center.X);
            var angle = MathF.Atan2(scenePointer.Y - center.Y, scenePointer.X - center.X);
            transform.Rotation = _start.Rotation + (angle - startAngle) * 180 / MathF.PI;
            return;
        }

        var delta = new Vector2(scenePointer.X - _pointerStart.X, scenePointer.Y - _pointerStart.Y);
        if (_operation == TransformOperation.Move) { transform.Position = new(_start.Position.X + delta.X, _start.Position.Y + delta.Y); return; }

        var radians = -_start.Rotation * MathF.PI / 180;
        var local = new Vector2(delta.X * MathF.Cos(radians) - delta.Y * MathF.Sin(radians), delta.X * MathF.Sin(radians) + delta.Y * MathF.Cos(radians));
        var left = _operation is TransformOperation.TopLeft or TransformOperation.BottomLeft;
        var top = _operation is TransformOperation.TopLeft or TransformOperation.TopRight;
        var width = Math.Max(1, _start.Size.X + (left ? -local.X : local.X));
        var height = Math.Max(1, _start.Size.Y + (top ? -local.Y : local.Y));
        transform.Size = new(width, height);
        transform.Position = new(_start.Position.X + (left ? _start.Size.X - width : 0), _start.Position.Y + (top ? _start.Size.Y - height : 0));
    }

    public void End() => _selected = null;

    private static Transform Copy(Transform source) => new() { Position = source.Position, Size = source.Size, Scale = source.Scale, Rotation = source.Rotation, Opacity = source.Opacity };
}
