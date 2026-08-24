using MawgliWallpaper.Core;

namespace MawgliWallpaper.Graphics;

public interface IRenderer : IDisposable
{
    void Initialize(nint windowHandle, int width, int height);
    RenderStatistics Render(Scene scene, Func<string, string> resolveAsset, RenderOptions options);
    void Resize(int width, int height);
}

public enum SceneScalingMode { Fill, Fit }
public sealed record RenderOptions(int ProjectWidth, int ProjectHeight, int TargetWidth, int TargetHeight, bool VSync = true, SceneScalingMode Scaling = SceneScalingMode.Fill);
public sealed record RenderStatistics(int TextureCount, int DrawCalls);
