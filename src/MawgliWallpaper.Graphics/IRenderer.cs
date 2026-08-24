using MawgliWallpaper.Core;

namespace MawgliWallpaper.Graphics;

public interface IRenderer : IDisposable
{
    void Initialize(nint windowHandle, int width, int height);
    void Render(Scene scene, Func<string, string> resolveAsset);
    void Resize(int width, int height);
}
