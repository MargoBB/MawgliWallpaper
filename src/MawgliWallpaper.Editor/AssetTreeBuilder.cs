using MawgliWallpaper.Core;

namespace MawgliWallpaper.Editor;

public sealed record AssetTreeItem(Guid Id, bool IsFolder, int Depth, bool HasChildren, bool IsExpanded, string Name, string RelativePath);

public static class AssetTreeBuilder
{
    public static bool HasChildren(WallpaperProject project, AssetFolder folder) => project.AssetFolders.Any(x => Parent(x.RelativePath).Equals(folder.RelativePath, StringComparison.OrdinalIgnoreCase)) || project.Assets.Any(x => Parent(x.RelativePath).Equals(folder.RelativePath, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<AssetTreeItem> Build(WallpaperProject project, string rootPath, IReadOnlySet<Guid> expandedFolders, string? search = null)
    {
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search))
            return project.Assets.Where(x => x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.RelativePath).Select(x => new AssetTreeItem(x.Id, false, 0, false, false, x.Name, x.RelativePath)).ToList();

        var result = new List<AssetTreeItem>();
        AddChildren(project, Normalize(rootPath), 0, expandedFolders, result);
        return result;
    }

    private static void AddChildren(WallpaperProject project, string parentPath, int depth, IReadOnlySet<Guid> expandedFolders, List<AssetTreeItem> result)
    {
        foreach (var folder in project.AssetFolders.Where(x => Parent(x.RelativePath).Equals(parentPath, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            var hasChildren = HasChildren(project, folder);
            var expanded = expandedFolders.Contains(folder.Id); result.Add(new(folder.Id, true, depth, hasChildren, expanded, folder.Name, folder.RelativePath));
            if (expanded) AddChildren(project, folder.RelativePath, depth + 1, expandedFolders, result);
        }
        result.AddRange(project.Assets.Where(x => Parent(x.RelativePath).Equals(parentPath, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(x => new AssetTreeItem(x.Id, false, depth, false, false, x.Name, x.RelativePath)));
    }

    private static string Normalize(string path) => path.Replace('\\', '/').Trim('/');
    private static string Parent(string path) { var value = Normalize(path); var index = value.LastIndexOf('/'); return index < 0 ? "Assets" : value[..index]; }
}
