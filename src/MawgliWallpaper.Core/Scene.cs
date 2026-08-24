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

    [JsonIgnore]
    public string DisplayName => $"{(GetComponent<ImageComponent>() is not null ? "Image" : GetComponent<TextComponent>() is not null ? "Text" : GetComponent<ClockComponent>() is not null ? "Clock" : GetComponent<DateComponent>() is not null ? "Date" : "Object")}  •  {Name}";

    public T? GetComponent<T>() where T : Component => Components.OfType<T>().FirstOrDefault();
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(ImageComponent), "image")]
[JsonDerivedType(typeof(TextComponent), "text")]
[JsonDerivedType(typeof(ClockComponent), "clock")]
[JsonDerivedType(typeof(DateComponent), "date")]
public abstract class Component
{
    public bool Enabled { get; set; } = true;
}

public sealed class ImageComponent : Component
{
    public string AssetPath { get; set; } = string.Empty;
}

public enum TextAlignment { Left, Center, Right }

public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    public static RgbaColor White => new(255, 255, 255);
}

public sealed class TextComponent : Component
{
    public string Content { get; set; } = "Hello World";
    public string FontFamily { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 32;
    public RgbaColor Color { get; set; } = RgbaColor.White;
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;
}

public sealed class ClockComponent : Component
{
    public string Format { get; set; } = "HH:mm";
    public string FontFamily { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 48;
    public RgbaColor Color { get; set; } = RgbaColor.White;
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;
}

public sealed class DateComponent : Component
{
    public string Format { get; set; } = "d MMMM yyyy";
    public string Culture { get; set; } = string.Empty;
    public string FontFamily { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 32;
    public RgbaColor Color { get; set; } = RgbaColor.White;
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;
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
