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
[JsonDerivedType(typeof(AnimationComponent), "animation")]
[JsonDerivedType(typeof(InteractionComponent), "interaction")]
public abstract class Component
{
    public bool Enabled { get; set; } = true;
}

public sealed class ImageComponent : Component
{
    public Guid AssetId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string AssetPath { get; set; } = string.Empty;
}

public enum AssetType { Unknown, Image, Font, Audio, Animation, Shader }
public enum AssetImportStatus { Imported, Missing, Invalid }

public sealed class ImageMetadata
{
    public int Width { get; set; }
    public int Height { get; set; }
    public string Format { get; set; } = string.Empty;
    public bool HasAlpha { get; set; }
}

public sealed class Asset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public AssetType Type { get; set; } = AssetType.Unknown;
    public string RelativePath { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string Extension { get; set; } = string.Empty;
    public bool IsAnimated { get; set; }
    public double? Duration { get; set; }
    public int? FrameCount { get; set; }
    public double? FrameRate { get; set; }
    public AssetImportStatus ImportStatus { get; set; } = AssetImportStatus.Imported;
    public ImageMetadata? Image { get; set; }
}

public sealed class AssetFolder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public AssetFolderColor Color { get; set; } = AssetFolderColor.Default;
}

public enum AssetFolderColor { Default, Blue, Green, Yellow, Orange, Red, Purple }

public enum TextAlignment { Left, Center, Right }
public enum VerticalTextAlignment { Top, Center, Bottom }

public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    public static RgbaColor White => new(255, 255, 255);
}

public sealed class TextStyle
{
    public string FontFamily { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 32;
    public RgbaColor Color { get; set; } = RgbaColor.White;
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;
    public VerticalTextAlignment VerticalAlignment { get; set; } = VerticalTextAlignment.Center;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
}

public abstract class TextualComponent : Component
{
    public TextStyle Style { get; set; } = new();
    [JsonIgnore] public string FontFamily { get => Style.FontFamily; set => Style.FontFamily = value; }
    [JsonIgnore] public float FontSize { get => Style.FontSize; set => Style.FontSize = value; }
    [JsonIgnore] public RgbaColor Color { get => Style.Color; set => Style.Color = value; }
    [JsonIgnore] public TextAlignment Alignment { get => Style.Alignment; set => Style.Alignment = value; }
    [JsonIgnore] public VerticalTextAlignment VerticalAlignment { get => Style.VerticalAlignment; set => Style.VerticalAlignment = value; }

    [JsonPropertyName("fontFamily"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyFontFamily { get => null; set { if (value is not null) Style.FontFamily = value; } }
    [JsonPropertyName("fontSize"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? LegacyFontSize { get => null; set { if (value is not null) Style.FontSize = value.Value; } }
    [JsonPropertyName("color"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RgbaColor? LegacyColor { get => null; set { if (value is not null) Style.Color = value.Value; } }
    [JsonPropertyName("alignment"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TextAlignment? LegacyAlignment { get => null; set { if (value is not null) Style.Alignment = value.Value; } }
}

public sealed class TextComponent : TextualComponent
{
    public string Content { get; set; } = "Hello World";
}

public sealed class ClockComponent : TextualComponent
{
    public ClockComponent() => Style.FontSize = 48;
    public string Format { get; set; } = "HH:mm";
    public bool ShowSeconds { get; set; }
    public bool Use24Hour { get; set; } = true;
}

public sealed class DateComponent : TextualComponent
{
    public string Format { get; set; } = "d MMMM yyyy";
    public string Culture { get; set; } = string.Empty;
}

public sealed class AnimationComponent : Component
{
    public List<AnimationClip> Clips { get; set; } = [];
    public Guid ActiveClipId { get; set; }
    public bool HasBaseTransform { get; set; }
    public Transform BaseTransform { get; set; } = new();
}

public enum InteractionEventType { MouseEnter, MouseLeave, MouseMove, LeftMouseDown, LeftMouseUp, LeftClick, RightClick, MiddleClick, DoubleClick }
public enum InteractionActionType { None, PlayAnimation, StopAnimation, ToggleAnimation, SetAnimationTime, ResetAnimation, Move, Rotate, Scale, SetOpacity }
public sealed class InteractionBinding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public InteractionActionType Action { get; set; }
    public Guid AnimationClipId { get; set; }
    public double Value { get; set; }
    public double ValueY { get; set; }
}
public sealed class InteractionComponent : Component
{
    public Dictionary<InteractionEventType, InteractionBinding> Bindings { get; set; } = [];
    public InteractionBinding Binding(InteractionEventType eventType) { if (!Bindings.TryGetValue(eventType,out var binding)) Bindings[eventType]=binding=new(); return binding; }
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
    public const int CurrentVersion = 4;
    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; } = "Untitled";
    public Resolution Resolution { get; set; } = new();
    public List<Asset> Assets { get; set; } = [];
    public List<AssetFolder> AssetFolders { get; set; } = [];
    public Scene Scene { get; set; } = new();
}

public sealed class Resolution
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
}
