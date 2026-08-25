using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public static class AssetSceneDropService
{
    public static GameObject CreateImage(SceneEditor editor, Asset asset, Vector2? dropCenter = null)
    {
        var width = asset.Image?.Width ?? 100; var height = asset.Image?.Height ?? 100;
        var item = editor.AddImage(asset.Id, asset.Name, new(width, height));
        if (dropCenter is { } center) item.Transform.Position = new(center.X - width / 2f, center.Y - height / 2f);
        return item;
    }
}
