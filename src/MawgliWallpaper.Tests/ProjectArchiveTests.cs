using System.IO.Compression;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class ProjectArchiveTests
{
    [Fact]
    public void Scene_StoresImageAsComponent()
    {
        var item = new GameObject { Name = "Background" }; item.Components.Add(new ImageComponent { AssetPath = "assets/bg.png" });
        var scene = new Scene(); scene.Objects.Add(item);
        Assert.Equal("assets/bg.png", scene.Objects[0].GetComponent<ImageComponent>()!.AssetPath);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsManifestAndAsset()
    {
        var root = Path.Combine(Path.GetTempPath(), "MawgliTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "pixel.png"); File.WriteAllBytes(source, [137, 80, 78, 71]);
            var path = Path.Combine(root, "sample.mwp"); var store = new ProjectArchive(); var project = store.CreateProject("Test", 800, 600); store.AddImage(project, source); store.Save(project, path);
            using var loaded = store.Load(path); var image = loaded.Project.Scene.Objects.Single().GetComponent<ImageComponent>()!; var asset = loaded.Project.Assets.Single(x => x.Id == image.AssetId);
            Assert.Equal(WallpaperProject.CurrentVersion, loaded.Project.Version); Assert.Equal("Test", loaded.Project.Name); Assert.True(File.Exists(loaded.ResolveAsset(image.AssetId.ToString())));
            using var zip = ZipFile.OpenRead(path); Assert.Contains(zip.Entries, x => x.FullName == "project.json"); Assert.Contains(zip.Entries, x => x.FullName == asset.RelativePath);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Load_RejectsInvalidArchive()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mwp"); File.WriteAllText(path, "not a zip");
        try { Assert.ThrowsAny<InvalidDataException>(() => new ProjectArchive().Load(path)); } finally { File.Delete(path); }
    }
}
