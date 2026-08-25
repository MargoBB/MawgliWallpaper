using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public sealed record AssetInspectorInfo(string Name, string Type, string Path, int Width, int Height, string Format, bool HasAlpha, long FileSize, Guid AssetId)
{
    public static AssetInspectorInfo From(Asset asset) => new(asset.Name, asset.Type.ToString(), asset.RelativePath, asset.Image?.Width ?? 0, asset.Image?.Height ?? 0, asset.Image?.Format ?? string.Empty, asset.Image?.HasAlpha == true, asset.FileSize, asset.Id);
}
