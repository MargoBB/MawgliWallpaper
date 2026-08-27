using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public sealed record AssetInspectorInfo(string Name, string Type, string Path, string Extension, int Width, int Height, string Format, bool HasAlpha, long FileSize, Guid AssetId, AssetImportStatus Status, int UsageCount, bool IsAnimated, double? Duration, int? FrameCount, double? FrameRate)
{
    public static AssetInspectorInfo From(Asset asset, int usageCount = 0) => new(asset.Name, asset.Type.ToString(), asset.RelativePath, asset.Extension, asset.Image?.Width ?? 0, asset.Image?.Height ?? 0, asset.Image?.Format ?? string.Empty, asset.Image?.HasAlpha == true, asset.FileSize, asset.Id, asset.ImportStatus, usageCount, asset.IsAnimated, asset.Duration, asset.FrameCount, asset.FrameRate);
}
