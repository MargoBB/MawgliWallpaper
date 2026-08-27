using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text.Json;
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

    [Fact]
    public void TenAssetsAcrossFiftyObjectsDecodeOnlyTenResources()
    {
        var cache=new AssetCache<object>(); var ids=Enumerable.Range(0,10).Select(_=>Guid.NewGuid()).ToArray();
        for (var index=0;index<50;index++) cache.Get(ids[index%ids.Length],()=>new object());
        Assert.Equal(10,cache.DiskLoads); Assert.Equal(40,cache.CacheHits); Assert.Equal(10,cache.Count);
    }

    [Fact]
    public void CacheReferenceLifetimeUnloadsOnlyUnusedAssets()
    {
        var cache=new AssetCache<object>(); var used=Guid.NewGuid(); var unused=Guid.NewGuid();
        var first=cache.Acquire(used,()=>new object()); var second=cache.Acquire(used,()=>new object()); cache.Get(unused,()=>new object());
        Assert.Same(first,second); Assert.Equal(2,cache.ReferenceCount(used)); Assert.Equal(1,cache.UnloadUnused()); Assert.Equal(1,cache.Count);
        Assert.True(cache.Release(used)); Assert.Equal(0,cache.UnloadUnused()); Assert.True(cache.Release(used)); Assert.Equal(1,cache.UnloadUnused()); Assert.Equal(0,cache.Count);
    }

    [Fact]
    public void ReplacePreservesAssetIdObjectReferencesAndAnimation()
    {
        using var scope=new AssetTestScope(); var original=scope.Image("old.png",true); var replacement=scope.Image("new.bmp",false); var archive=new ProjectArchive(); var project=archive.CreateProject("Replace"); var asset=archive.ImportImage(project,original)!; var editor=new SceneEditor(project.Scene); var item=editor.AddImage(asset.Id,"Shared",new(12,8)); item.Components.Add(new AnimationComponent { Clips=[new AnimationClip { Name="Move",Tracks=[new AnimationTrack { TargetObjectId=item.Id,Property=AnimationProperty.PositionX,Keyframes=[new Keyframe { Time=0,Value=1 },new Keyframe { Time=1,Value=2 }] }] }] });
        var objectId=item.Id; Assert.True(archive.ReplaceAsset(project,asset.Id,replacement));
        Assert.Equal(asset.Id,project.Assets.Single().Id); Assert.Equal(objectId,project.Scene.Objects.Single().Id); Assert.Equal(asset.Id,project.Scene.Objects.Single().GetComponent<ImageComponent>()!.AssetId); Assert.Single(project.Scene.Objects.Single().GetComponent<AnimationComponent>()!.Clips); Assert.Equal(".bmp",asset.Extension); Assert.Equal(AssetImportStatus.Imported,asset.ImportStatus);
    }

    [Fact]
    public void ImportReplaceAndDeleteParticipateInExistingUndoRedoHistory()
    {
        using var scope=new AssetTestScope(); var first=scope.Image("first.png",true); var second=scope.Image("second.bmp",false); var archive=new ProjectArchive(); var project=archive.CreateProject("History"); var sceneHistory=new SceneEditor(project.Scene); var history=new AssetHistoryService(sceneHistory,new AssetManager(archive),project);
        var asset=history.ImportImage(first)!; var id=asset.Id; Assert.True(sceneHistory.CanUndo); Assert.True(sceneHistory.Undo()); Assert.Empty(project.Assets); Assert.True(sceneHistory.Redo()); Assert.Equal(id,project.Assets.Single().Id);
        Assert.True(history.Replace(id,second)); Assert.Equal(".bmp",project.Assets.Single().Extension); Assert.True(sceneHistory.Undo()); Assert.Equal(".png",project.Assets.Single().Extension); Assert.True(sceneHistory.Redo()); Assert.Equal(".bmp",project.Assets.Single().Extension);
        Assert.True(history.Delete(id)); Assert.Empty(project.Assets); Assert.True(sceneHistory.Undo()); Assert.Equal(id,project.Assets.Single().Id); Assert.True(sceneHistory.Redo()); Assert.Empty(project.Assets);
    }

    [Fact]
    public void MissingAssetLoadsProjectAndKeepsReferencesWithMissingStatus()
    {
        using var scope=new AssetTestScope(); var archive=new ProjectArchive(); var project=archive.CreateProject("Missing"); var id=Guid.NewGuid(); project.Assets.Add(new Asset { Id=id,Name="gone",Type=AssetType.Image,RelativePath="Assets/Images/gone.png",Extension=".png" }); new SceneEditor(project.Scene).AddImage(id,"Gone",new(12,8)); var path=Path.Combine(scope.Root,"missing.mwp"); archive.Save(project,path);
        using var loaded=archive.Load(path); Assert.Equal(AssetImportStatus.Missing,loaded.Project.Assets.Single().ImportStatus); Assert.Equal(id,loaded.Project.Scene.Objects.Single().GetComponent<ImageComponent>()!.AssetId); Assert.False(archive.TryResolveAsset(loaded.Project,id,out _));
    }

    [Fact]
    public void MetadataAndFutureAnimationFieldsRoundTripWithoutEnablingPlayback()
    {
        using var scope=new AssetTestScope(); var archive=new ProjectArchive(); var project=archive.CreateProject("Metadata"); var asset=archive.ImportImage(project,scope.Image("still.png",true))!; asset.IsAnimated=true; asset.Duration=2.5; asset.FrameCount=30; asset.FrameRate=12; var path=Path.Combine(scope.Root,"metadata.mwp"); archive.Save(project,path);
        using var loaded=archive.Load(path); var actual=loaded.Project.Assets.Single(); Assert.Equal(".png",actual.Extension); Assert.True(actual.IsAnimated); Assert.Equal(2.5,actual.Duration); Assert.Equal(30,actual.FrameCount); Assert.Equal(12,actual.FrameRate); Assert.Equal(AssetImportStatus.Imported,actual.ImportStatus);
    }

    [Fact]
    public void LegacyAbsoluteAssetPathLoadsAndMigratesMetadataWithoutMovingSource()
    {
        using var scope=new AssetTestScope(); var source=scope.Image("legacy.png",true); var archive=new ProjectArchive(); var project=archive.CreateProject("Legacy absolute"); var asset=archive.ImportImage(project,source)!; var path=Path.Combine(scope.Root,"legacy.mwp"); archive.Save(project,path); asset.RelativePath=source;
        using (var zip=ZipFile.Open(path,ZipArchiveMode.Update)) { zip.GetEntry("project.json")!.Delete(); var manifest=zip.CreateEntry("project.json"); using var stream=manifest.Open(); JsonSerializer.Serialize(stream,project,new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        using var loaded=archive.Load(path); var migrated=loaded.Project.Assets.Single(); Assert.Equal(asset.Id,migrated.Id); Assert.Equal("Assets/Images/legacy.png",migrated.RelativePath); Assert.DoesNotContain(scope.Root,migrated.RelativePath,StringComparison.OrdinalIgnoreCase); Assert.True(archive.TryResolveAsset(loaded.Project,migrated.Id,out var resolved)); Assert.Equal(source,resolved); Assert.True(File.Exists(source));
    }

    private sealed class AssetTestScope : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "MawgliAssetTests", Guid.NewGuid().ToString("N"));
        public AssetTestScope() => Directory.CreateDirectory(Root);
        public string Image(string name, bool alpha) { var path = Path.Combine(Root, name); using var bitmap = new Bitmap(12, 8, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb); using var graphics = System.Drawing.Graphics.FromImage(bitmap); graphics.Clear(alpha ? Color.FromArgb(128, 10, 20, 30) : Color.CornflowerBlue); bitmap.Save(path, Path.GetExtension(path).ToLowerInvariant() switch { ".png" => ImageFormat.Png, ".jpg" or ".jpeg" => ImageFormat.Jpeg, _ => ImageFormat.Bmp }); return path; }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
}
