using System.Drawing;
using System.Drawing.Imaging;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;

namespace MawgliWallpaper.Tests;

public sealed class AssetManagerTests
{
    [Theory]
    [InlineData("png", true)]
    [InlineData("jpg", false)]
    [InlineData("bmp", false)]
    public void ImportsSupportedImagesWithStableUniqueIdsAndMetadata(string extension, bool alpha)
    {
        using var scope = new AssetTestScope(); var path = scope.Image($"sample.{extension}", alpha); var archive = new ProjectArchive(); var project = archive.CreateProject("Assets");
        var first = archive.ImportImage(project, path)!; var second = archive.ImportImage(project, path, AssetConflictAction.KeepBoth)!;
        Assert.NotEqual(first.Id, second.Id); Assert.Equal(12, first.Image!.Width); Assert.Equal(8, first.Image.Height); Assert.Equal(extension.ToUpperInvariant(), first.Image.Format); Assert.Equal(alpha, first.Image.HasAlpha); Assert.True(first.FileSize > 0); Assert.StartsWith("Assets/Images/", first.RelativePath); Assert.DoesNotContain(":", first.RelativePath);
    }

    [Fact]
    public void DuplicateConflictSupportsReplaceKeepBothAndCancel()
    {
        using var scope = new AssetTestScope(); var path = scope.Image("Character.png", true); var archive = new ProjectArchive(); var project = archive.CreateProject("Assets"); var original = archive.ImportImage(project, path)!;
        var replacement = archive.ImportImage(project, path, AssetConflictAction.Replace)!; Assert.Equal(original.Id, replacement.Id); Assert.Single(project.Assets);
        var kept = archive.ImportImage(project, path, AssetConflictAction.KeepBoth)!; Assert.NotEqual(original.Id, kept.Id); Assert.EndsWith("Character_1.png", kept.RelativePath);
        Assert.Null(archive.ImportImage(project, path, AssetConflictAction.Cancel)); Assert.Equal(2, project.Assets.Count);
        var stableId = kept.Id; Assert.True(archive.RenameAsset(project, kept.Id, "Hero")); Assert.Equal(stableId, kept.Id); Assert.EndsWith("Hero.png", kept.RelativePath);
    }

    [Fact]
    public void SharedAssetSaveLoadDeleteAndPortabilityPreserveReferences()
    {
        using var scope = new AssetTestScope(); var source = scope.Image("Character.png", true); var archive = new ProjectArchive(); var project = archive.CreateProject("Portable"); var asset = archive.ImportImage(project, source)!; var editor = new SceneEditor(project.Scene);
        var objects = Enumerable.Range(0, 3).Select(_ => editor.AddImage(asset.Id, "Character", new(12, 8))).ToArray(); Assert.All(objects, x => Assert.Equal(asset.Id, x.GetComponent<ImageComponent>()!.AssetId));
        var first = Path.Combine(scope.Root, "one", "project.mwp"); archive.Save(project, first); var moved = Path.Combine(scope.Root, "moved", "project.mwp"); Directory.CreateDirectory(Path.GetDirectoryName(moved)!); File.Copy(first, moved);
        using var loaded = archive.Load(moved); Assert.Equal(asset.Id, loaded.Project.Assets.Single().Id); Assert.All(loaded.Project.Scene.Objects, x => Assert.Equal(asset.Id, x.GetComponent<ImageComponent>()!.AssetId)); Assert.True(File.Exists(loaded.ResolveAsset(asset.Id.ToString())));
        Assert.True(archive.DeleteAsset(loaded.Project, asset.Id)); Assert.Equal(3, loaded.Project.Scene.Objects.Count); Assert.All(loaded.Project.Scene.Objects, x => Assert.Equal(asset.Id, x.GetComponent<ImageComponent>()!.AssetId)); Assert.False(archive.TryResolveAsset(loaded.Project, asset.Id, out _));
    }

    [Fact]
    public void CacheLoadsOneSharedAssetOnceAndDeleteUnusedOrUsedKeepsObjects()
    {
        var cache = new AssetCache<object>(); var id = Guid.NewGuid(); var loads = 0; var objects = Enumerable.Range(0, 10).Select(_ => cache.Get(id, () => { loads++; return new object(); })).ToArray(); Assert.Equal(1, loads); Assert.Equal(1, cache.DiskLoads); Assert.Equal(9, cache.CacheHits); Assert.All(objects, x => Assert.Same(objects[0], x));
        using var scope = new AssetTestScope(); var archive = new ProjectArchive(); var project = archive.CreateProject("Delete"); var unused = archive.ImportImage(project, scope.Image("unused.bmp", false))!; Assert.True(archive.DeleteAsset(project, unused.Id)); Assert.Empty(project.Assets);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(50)]
    [InlineData(100)]
    public void RegistryScalesToExpectedAssetCounts(int count)
    {
        using var scope = new AssetTestScope(); var archive = new ProjectArchive(); var project = archive.CreateProject("Scale");
        for (var index = 0; index < count; index++) archive.ImportImage(project, scope.Image($"asset_{index}.bmp", false));
        Assert.Equal(count, project.Assets.Count); Assert.Equal(count, project.Assets.Select(x => x.Id).Distinct().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(50)]
    public void SharedResourceObjectCountsStillLoadBitmapOnce(int count)
    {
        var cache = new AssetCache<object>(); var id = Guid.NewGuid(); for (var index = 0; index < count; index++) cache.Get(id, () => new object()); Assert.Equal(1, cache.DiskLoads); Assert.Equal(count - 1, cache.CacheHits);
    }

    private sealed class AssetTestScope : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "MawgliAssetTests", Guid.NewGuid().ToString("N"));
        public AssetTestScope() => Directory.CreateDirectory(Root);
        public string Image(string name, bool alpha) { var path = Path.Combine(Root, name); using var bitmap = new Bitmap(12, 8, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb); using var graphics = System.Drawing.Graphics.FromImage(bitmap); graphics.Clear(alpha ? Color.FromArgb(128, 10, 20, 30) : Color.CornflowerBlue); bitmap.Save(path, Path.GetExtension(path).ToLowerInvariant() switch { ".png" => ImageFormat.Png, ".jpg" or ".jpeg" => ImageFormat.Jpeg, _ => ImageFormat.Bmp }); return path; }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
}
