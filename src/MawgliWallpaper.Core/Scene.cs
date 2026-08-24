using System.Text.Json.Serialization;

namespace MawgliWallpaper.Core;

public sealed class Scene
{
    public List<GameObject> Objects { get; init; } = [];
}

public sealed class GameObject
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Object";
    public bool Enabled { get; set; } = true;
    public Transform Transform { get; init; } = new();
    public List<Component> Components { get; init; } = [];

    public T? GetComponent<T>() where T : Component => Components.OfType<T>().FirstOrDefault();
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(ImageComponent), "image")]
public abstract class Component
{
    public bool Enabled { get; set; } = true;
}

public sealed class ImageComponent : Component
{
    public string AssetPath { get; set; } = string.Empty;
}

public sealed class Transform
{
    public Vector2 Position { get; set; } = Vector2.Zero;
    public Vector2 Size { get; set; } = new(100, 100);
    public Vector2 Scale { get; set; } = Vector2.One;
    public float Rotation { get; set; }
    public float Opacity { get; set; } = 1f;
}

public readonly record struct Vector2(float X, float Y)
{
    public static Vector2 Zero => new(0, 0);
    public static Vector2 One => new(1, 1);
}

public sealed class WallpaperProject
{
    public const int CurrentVersion = 2;
    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; } = "Untitled";
    public Resolution Resolution { get; set; } = new();
    public Scene Scene { get; set; } = new();
}

public sealed class Resolution
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
}
