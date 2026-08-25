using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfPoint = System.Windows.Point;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using Path = System.IO.Path;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using TextBox = System.Windows.Controls.TextBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfComboBoxItem = System.Windows.Controls.ComboBoxItem;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfListBoxItem = System.Windows.Controls.ListBoxItem;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using Ellipse = System.Windows.Shapes.Ellipse;
using Line = System.Windows.Shapes.Line;
using Transform = MawgliWallpaper.Core.Transform;
using MessageBox = System.Windows.MessageBox;

namespace MawgliWallpaper.Editor;

public partial class MainWindow : Window
{
    private readonly ProjectArchive _archive = new();
    private readonly AssetManager _assetManager;
    private WallpaperProject _project;
    private SceneEditor _sceneEditor;
    private LoadedProject? _loaded;
    private string? _projectPath;
    private Guid? _selectedId;
    private Guid? _lastAffectedId;
    private bool _dirty;
    private bool _updatingInspector;
    private bool _dragging;
    private Scene? _dragBefore;
    private readonly TransformTool _transformTool = new();
    private readonly DispatcherTimer _widgetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<Guid, TextBlock> _widgetPreviews = [];
    private readonly Dictionary<Guid, Border> _objectVisuals = [];
    private readonly Dictionary<string, BitmapSource> _bitmapCache = new(StringComparer.OrdinalIgnoreCase);
    private WpfPoint _assetDragStart;
    private AssetDragPayload? _assetDragPayload;
    private string _assetFolderPath = "Assets";
    private Guid? _selectedAssetId;
    private readonly HashSet<Guid> _expandedAssetFolders = [];
    private WpfListBoxItem? _assetDropTarget;
    private readonly Dictionary<TransformOperation, Ellipse> _transformHandles = [];
    private Line? _rotationGuide;
    private TransformOperation _activeTransformOperation;
    private WpfPoint _hierarchyDragStart;
    private Guid? _hierarchyDragId;
    private WpfListBoxItem? _dropIndicator;
    private int _dropInsertionIndex;
    private readonly EditorDragProfiler _dragProfiler = new();
    private bool _profilingEnabled;
    private const int MinimumZoom = 50;
    private const int MaximumZoom = 250;
    private const int ZoomStep = 10;
    private int _viewportZoomPercent = 100;
    private double _baseFitScale = 1;
    private bool _panning;
    private bool _spacePanActive;
    private WpfPoint _panStart;
    private double _panStartX;
    private double _panStartY;

    public MainWindow()
    {
        InitializeComponent();
        _assetManager = new AssetManager(_archive);
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene);
        var monitors = new List<MonitorChoice> { new("All Monitors", null) };
        monitors.AddRange(System.Windows.Forms.Screen.AllScreens.Select((screen, index) => new MonitorChoice($"Monitor {index}: {screen.DeviceName}", screen.DeviceName)));
        MonitorSelector.ItemsSource = monitors; _widgetTimer.Tick += (_, _) => { UpdateWidgetPreviews(); UpdatePerformanceOverlay(); }; _widgetTimer.Start();
        SceneCanvas.LayoutUpdated += (_, _) => { if (_profilingEnabled) _dragProfiler.LayoutUpdated(); }; CompositionTarget.Rendering += CompositionTarget_Rendering; RefreshAll("New scene");
        if (Environment.GetEnvironmentVariable("MAWGLI_EDITOR_DIAGNOSTICS_OUTPUT") is { Length: > 0 } output) Loaded += async (_, _) => await RunAutomatedDiagnosticsAsync(output);
    }

    private GameObject? Selected => _selectedId is Guid id ? _project.Scene.Objects.FirstOrDefault(x => x.Id == id) : null;
    private double ViewportActualScale => ViewportScaleCalculator.Actual(_baseFitScale, _viewportZoomPercent);

    private void PreviewViewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var mouse = e.GetPosition(PreviewViewport); var sceneAnchor = e.GetPosition(SceneCanvas);
        if (!ChangeViewportZoomByWheel(e.Delta)) { e.Handled = true; return; }
        PreviewViewport.UpdateLayout(); var projected = SceneCanvas.TranslatePoint(sceneAnchor, PreviewViewport); ViewportPanTransform.X += mouse.X - projected.X; ViewportPanTransform.Y += mouse.Y - projected.Y; e.Handled = true;
    }
    private void PreviewViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateBaseFitScale();
    private void PreviewViewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left && _spacePanActive)
        {
            BeginPan(e.GetPosition(PreviewViewport)); e.Handled = true; return;
        }
        if (e.ChangedButton == MouseButton.Left && ReferenceEquals(e.OriginalSource, PreviewViewport)) { ClearSelection(); e.Handled = true; }
    }
    private void PreviewViewport_MouseMove(object sender, WpfMouseEventArgs e) { if (_panning) { UpdatePan(e.GetPosition(PreviewViewport)); e.Handled = true; } }
    private void PreviewViewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning || e.ChangedButton is not (MouseButton.Middle or MouseButton.Left)) return; EndPan(); e.Handled = true;
    }
    private void BeginPan(WpfPoint point)
    {
        _panning = true; _panStart = point; _panStartX = ViewportPanTransform.X; _panStartY = ViewportPanTransform.Y; PreviewViewport.Cursor = Cursors.SizeAll; PreviewViewport.CaptureMouse();
    }
    private void UpdatePan(WpfPoint point) { var pan = ViewportScaleCalculator.Pan(_panStartX, _panStartY, _panStart.X, _panStart.Y, point.X, point.Y); ViewportPanTransform.X = pan.X; ViewportPanTransform.Y = pan.Y; }
    private void EndPan() { _panning = false; PreviewViewport.ReleaseMouseCapture(); PreviewViewport.Cursor = _spacePanActive ? Cursors.Hand : Cursors.Arrow; }
    private bool ChangeViewportZoomByWheel(int delta) => SetViewportZoom(_viewportZoomPercent + (delta > 0 ? ZoomStep : -ZoomStep));
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetViewportZoom(_viewportZoomPercent + ZoomStep);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetViewportZoom(_viewportZoomPercent - ZoomStep);
    private void ZoomBox_KeyDown(object sender, WpfKeyEventArgs e) { if (e.Key == Key.Enter) { CommitZoomText(); Keyboard.ClearFocus(); e.Handled = true; } }
    private void ZoomBox_Commit(object sender, RoutedEventArgs e) => CommitZoomText();
    private void CommitZoomText()
    {
        var text = ZoomBox.Text.Trim().TrimEnd('%').Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) SetViewportZoom((int)Math.Round(value));
        else ZoomBox.Text = $"{_viewportZoomPercent}%";
    }
    private bool SetViewportZoom(int percent)
    {
        var clamped = Math.Clamp(percent, MinimumZoom, MaximumZoom); ZoomBox.Text = $"{clamped}%"; if (clamped == _viewportZoomPercent) return false;
        _viewportZoomPercent = clamped; ApplyViewportScale(); return true;
    }
    private void UpdateBaseFitScale()
    {
        var width = Math.Max(1, PreviewViewport.ActualWidth); var height = Math.Max(1, PreviewViewport.ActualHeight);
        _baseFitScale = ViewportScaleCalculator.Fit(SceneCanvas.Width, SceneCanvas.Height, width, height); ApplyViewportScale();
    }
    private void ApplyViewportScale()
    {
        var scale = ViewportActualScale; ViewportZoomTransform.ScaleX = scale; ViewportZoomTransform.ScaleY = scale; UpdateSelectionVisuals();
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; _loaded?.Dispose(); _loaded = null; _bitmapCache.Clear(); _projectPath = null; _selectedId = null; _selectedAssetId = null; _assetFolderPath = "Assets";
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene); SetDirty(false); RefreshAll("New scene");
    }

    private void AddImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Static Images|*.png;*.jpg;*.jpeg;*.bmp" }; if (dialog.ShowDialog() != true) return;
        var asset = ImportImageAsset(dialog.FileName); if (asset is null) return; var item = _sceneEditor.AddImage(asset.Id, asset.Name, new Vector2(asset.Image!.Width, asset.Image.Height)); _selectedId = item.Id; SetDirty(true); RefreshAll($"Added object: {item.Name}");
    }
    private Asset? ImportImageAsset(string path, string? folderPath = null)
    {
        folderPath ??= _assetFolderPath; var conflict = _project.Assets.Any(x => ParentAssetPath(x.RelativePath).Equals(folderPath, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(x.RelativePath).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)); var action = AssetConflictAction.KeepBoth;
        if (conflict) { var choice = MessageBox.Show("An asset with this file name already exists.\n\nYes: Replace\nNo: Keep Both\nCancel: Cancel", "Import Asset", MessageBoxButton.YesNoCancel, MessageBoxImage.Question); action = choice switch { MessageBoxResult.Yes => AssetConflictAction.Replace, MessageBoxResult.No => AssetConflictAction.KeepBoth, _ => AssetConflictAction.Cancel }; }
        var asset = _assetManager.ImportImage(_project, path, action, folderPath); if (asset is not null) { _bitmapCache.Clear(); SetDirty(true); RefreshAssetBrowser(); StatusText.Text = $"Imported asset: {asset.Name}"; } return asset;
    }
    private void ImportAsset_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Image Assets|*.png;*.jpg;*.jpeg;*.bmp", Multiselect = true }; if (dialog.ShowDialog() != true) return; foreach (var path in dialog.FileNames) ImportImageAsset(path); }
    private void AddText_Click(object sender, RoutedEventArgs e) => SelectCreated(_sceneEditor.AddText());
    private void AddClock_Click(object sender, RoutedEventArgs e) => SelectCreated(_sceneEditor.AddClock());
    private void AddDate_Click(object sender, RoutedEventArgs e) => SelectCreated(_sceneEditor.AddDate());
    private void SelectCreated(GameObject item) { _selectedId = item.Id; SetDirty(true); RefreshAll($"Added object: {item.Name}"); }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedId is not Guid id || !_sceneEditor.Delete(id)) return; _lastAffectedId = id; _selectedId = null; SetDirty(true); RefreshAll("Object deleted");
    }
    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedId is not Guid id) return; var copy = _sceneEditor.Duplicate(id); if (copy is null) return; _selectedId = copy.Id; SetDirty(true); RefreshAll($"Duplicated: {copy.Name}");
    }
    private void Up_Click(object sender, RoutedEventArgs e) { if (_selectedId is Guid id && _sceneEditor.MoveUp(id)) { SetDirty(true); RefreshAll("Object moved up"); } }
    private void Down_Click(object sender, RoutedEventArgs e) { if (_selectedId is Guid id && _sceneEditor.MoveDown(id)) { SetDirty(true); RefreshAll("Object moved down"); } }
    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        var current = _selectedId; if (!_sceneEditor.Undo()) return;
        _selectedId = current is Guid id && _project.Scene.Objects.Any(x => x.Id == id) ? id : _lastAffectedId is Guid restored && _project.Scene.Objects.Any(x => x.Id == restored) ? restored : null;
        SetDirty(true); RefreshAll("Undo");
    }
    private void Redo() { if (!_sceneEditor.Redo()) return; if (_selectedId is Guid id && _project.Scene.Objects.All(x => x.Id != id)) _selectedId = null; SetDirty(true); RefreshAll("Redo"); }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveProject();
    private bool SaveProject()
    {
        if (_projectPath is null) return SaveProjectAs();
        _archive.Save(_project, _projectPath); SetDirty(false); StatusText.Text = $"Saved: {_projectPath}"; return true;
    }
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveProjectAs();
    private bool SaveProjectAs()
    {
        var dialog = new SaveFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp", DefaultExt = ".mwp", FileName = _project.Name };
        if (dialog.ShowDialog() != true) return false; _projectPath = dialog.FileName; return SaveProject();
    }

    private void CloseProject_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; _loaded?.Dispose(); _loaded = null; _bitmapCache.Clear(); _projectPath = null; _selectedId = null; _selectedAssetId = null; _assetFolderPath = "Assets";
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene); SetDirty(false); RefreshAll("Project closed");
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; var dialog = new OpenFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp" }; if (dialog.ShowDialog() != true) return;
        var next = _archive.Load(dialog.FileName); _loaded?.Dispose(); _bitmapCache.Clear(); _loaded = next; _project = next.Project; _sceneEditor = new(_project.Scene); _projectPath = dialog.FileName; _selectedAssetId = null; _assetFolderPath = "Assets";
        _selectedId = _project.Scene.Objects.FirstOrDefault()?.Id; SetDirty(false); RefreshAll($"Loaded: {_project.Name}");
    }

    private void RefreshAssetBrowser()
    {
        if (!_assetFolderPath.Equals("Assets", StringComparison.OrdinalIgnoreCase) && !_project.AssetFolders.Any(x => x.RelativePath.Equals(_assetFolderPath, StringComparison.OrdinalIgnoreCase))) _assetFolderPath = "Assets";
        var search = AssetSearchBox.Text.Trim(); var entries = AssetTreeBuilder.Build(_project, _assetFolderPath, _expandedAssetFolders, search).Select(node =>
        {
            if (node.IsFolder) return AssetBrowserEntry.ForFolder(_project.AssetFolders.Single(x => x.Id == node.Id), node.Depth, node.HasChildren, node.IsExpanded);
            var asset = _project.Assets.Single(x => x.Id == node.Id); var location = search.Length == 0 ? string.Empty : ParentAssetPath(asset.RelativePath)["Assets".Length..].Trim('/'); return AssetBrowserEntry.ForAsset(asset, AssetThumbnail(asset), node.Depth, location);
        }).ToList();
        AssetList.ItemsSource = entries; if (_selectedAssetId is Guid id) AssetList.SelectedItem = entries.FirstOrDefault(x => x.Asset?.Id == id); RefreshBreadcrumb();
    }
    private void RefreshBreadcrumb() { AssetBreadcrumb.Children.Clear(); var parts = _assetFolderPath.Split('/'); var path = string.Empty; foreach (var part in parts) { path = path.Length == 0 ? part : $"{path}/{part}"; var target = path; var button = new System.Windows.Controls.Button { Content = part, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(1) }; button.Click += (_, _) => { _assetFolderPath = target; AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); }; AssetBreadcrumb.Children.Add(button); if (part != parts[^1]) AssetBreadcrumb.Children.Add(new TextBlock { Text = "/", Margin = new Thickness(2), VerticalAlignment = VerticalAlignment.Center }); } }
    private BitmapSource? AssetThumbnail(Asset asset) { if (!_assetManager.TryResolve(_project, asset.Id, out var path)) return null; return LoadBitmapCached(path); }
    private void AssetSearch_Changed(object sender, TextChangedEventArgs e) => RefreshAssetBrowser();
    private void AssetList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry { Asset: not null } entry) { _selectedAssetId = null; RefreshInspector(); return; } _selectedAssetId = entry.Asset.Id; _selectedId = null; HierarchyList.SelectedItem = null; UpdateSelectionVisuals(); RefreshInspector(); }
    private void AssetList_MouseDown(object sender, MouseButtonEventArgs e) { _assetDragStart = e.GetPosition(AssetList); _assetDragPayload = FindListItem(e.OriginalSource as DependencyObject)?.DataContext is AssetBrowserEntry entry ? new(entry.Asset?.Id ?? entry.Folder!.Id, entry.Folder is not null) : null; }
    private void AssetList_MouseMove(object sender, WpfMouseEventArgs e) { if (e.LeftButton != MouseButtonState.Pressed || _assetDragPayload is not { } payload) return; var point = e.GetPosition(AssetList); if (Math.Abs(point.X - _assetDragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - _assetDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return; System.Windows.DragDrop.DoDragDrop(AssetList, payload, WpfDragDropEffects.Copy | WpfDragDropEffects.Move); _assetDragPayload = null; }
    private string DropFolder(WpfDragEventArgs e) => FindListItem(e.OriginalSource as DependencyObject)?.DataContext is AssetBrowserEntry { Folder: not null } entry ? entry.Folder.RelativePath : _assetFolderPath;
    private void AssetList_DragOver(object sender, WpfDragEventArgs e) { ClearAssetDropTarget(); var valid = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) || e.Data.GetDataPresent(typeof(AssetDragPayload)); if (valid && FindListItem(e.OriginalSource as DependencyObject) is { DataContext: AssetBrowserEntry { Folder: not null } } target) { _assetDropTarget = target; target.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(55, 76, 104)); } e.Effects = valid ? WpfDragDropEffects.Move : WpfDragDropEffects.None; e.Handled = true; }
    private void AssetList_DragLeave(object sender, WpfDragEventArgs e) { if (!AssetList.IsMouseOver) ClearAssetDropTarget(); }
    private void AssetList_Drop(object sender, WpfDragEventArgs e) { var target = DropFolder(e); ClearAssetDropTarget(); if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths) foreach (var path in paths.Where(IsSupportedImage)) ImportImageAsset(path, target); else if (e.Data.GetData(typeof(AssetDragPayload)) is AssetDragPayload payload) { var changed = payload.IsFolder ? _assetManager.MoveFolder(_project, payload.Id, target) : _assetManager.MoveAsset(_project, payload.Id, target); if (changed) { SetDirty(true); RefreshAssetBrowser(); } } e.Handled = true; }
    private void ClearAssetDropTarget() { if (_assetDropTarget is not null) { _assetDropTarget.ClearValue(BackgroundProperty); _assetDropTarget = null; } }
    private void AssetFolderToggle_Click(object sender, RoutedEventArgs e) { if (sender is not System.Windows.Controls.Button { Tag: Guid id }) return; if (!_expandedAssetFolders.Add(id)) _expandedAssetFolders.Remove(id); RefreshAssetBrowser(); e.Handled = true; }
    private void SceneCanvas_AssetDragOver(object sender, WpfDragEventArgs e) { e.Effects = e.Data.GetData(typeof(AssetDragPayload)) is AssetDragPayload { IsFolder: false } payload && _project.Assets.Any(x => x.Id == payload.Id) ? WpfDragDropEffects.Copy : WpfDragDropEffects.None; e.Handled = true; }
    private void SceneCanvas_AssetDrop(object sender, WpfDragEventArgs e) { if (e.Data.GetData(typeof(AssetDragPayload)) is not AssetDragPayload { IsFolder: false } payload || _project.Assets.FirstOrDefault(x => x.Id == payload.Id) is not { } asset) return; var point = e.GetPosition(SceneCanvas); var item = AssetSceneDropService.CreateImage(_sceneEditor, asset, new((float)point.X, (float)point.Y)); _selectedAssetId = null; _selectedId = item.Id; SetDirty(true); RefreshAll($"Added {asset.Name} from Assets"); e.Handled = true; }
    private void AssetList_DoubleClick(object sender, MouseButtonEventArgs e) { OpenSelectedAssetEntry(); }
    private void AssetContextMenu_Opened(object sender, RoutedEventArgs e) { if (sender is not ContextMenu menu || AssetList.SelectedItem is not AssetBrowserEntry entry) return; foreach (var item in menu.Items.OfType<MenuItem>()) { var tag = item.Tag?.ToString(); item.Visibility = tag == "FolderOnly" && !entry.IsFolder || tag == "AssetOnly" && entry.IsFolder ? Visibility.Collapsed : Visibility.Visible; if (tag == "Open") item.Header = entry.IsFolder ? "Open" : "Preview"; } }
    private void OpenAssetEntry_Click(object sender, RoutedEventArgs e) => OpenSelectedAssetEntry();
    private void OpenSelectedAssetEntry() { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; if (entry.Folder is not null) { _assetFolderPath = entry.Folder.RelativePath; AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); return; } if (entry.Asset is null) return; if (AssetSearchBox.Text.Length > 0) { _assetFolderPath = ParentAssetPath(entry.Asset.RelativePath); AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); return; } if (_assetManager.TryResolve(_project, entry.Asset.Id, out var path)) new Window { Owner = this, Title = entry.Asset.Name, Width = 800, Height = 600, Background = Brushes.Black, Content = new System.Windows.Controls.Image { Source = LoadBitmapCached(path), Stretch = Stretch.Uniform } }.ShowDialog(); }
    private void NewAssetFolder_Click(object sender, RoutedEventArgs e) { var parent = AssetList.SelectedItem is AssetBrowserEntry { Folder: not null } entry ? entry.Folder.RelativePath : _assetFolderPath; var name = Prompt("New Folder", "New Folder"); if (name is null) return; try { _assetManager.CreateFolder(_project, parent, name); SetDirty(true); RefreshAssetBrowser(); } catch (InvalidDataException error) { MessageBox.Show(error.Message, "New Folder", MessageBoxButton.OK, MessageBoxImage.Warning); } }
    private void RenameAssetEntry_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; var name = Prompt(entry.Folder is null ? "Rename Asset" : "Rename Folder", entry.Name); if (name is null) return; var changed = entry.Asset is not null ? _assetManager.Rename(_project, entry.Asset.Id, name) : _assetManager.RenameFolder(_project, entry.Folder!.Id, name); if (!changed) { MessageBox.Show("The name is invalid or already exists.", "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); return; } _bitmapCache.Clear(); SetDirty(true); RefreshAssetBrowser(); RefreshInspector(); }
    private void DeleteAssetEntry_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; if (entry.Asset is not null) { var usages = _assetManager.UsageCount(_project, entry.Asset.Id); if (MessageBox.Show(usages > 0 ? $"This asset is used by {usages} objects.\n\nDelete anyway?" : "Delete this asset?", "Delete Asset", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return; _assetManager.Delete(_project, entry.Asset.Id); _selectedAssetId = null; } else { var prefix = entry.Folder!.RelativePath + "/"; var assets = _project.Assets.Count(x => x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); var folders = _project.AssetFolders.Count(x => x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); if (MessageBox.Show($"This folder contains {assets} assets and {folders} subfolders.\n\nDelete folder and all contents?", "Delete Folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return; _assetManager.DeleteFolder(_project, entry.Folder.Id); } _bitmapCache.Clear(); SetDirty(true); RefreshAll("Asset entry deleted"); }
    private void RevealAsset_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is AssetBrowserEntry { Asset: not null } entry && _assetManager.TryResolve(_project, entry.Asset.Id, out var path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
    private void AssetProperties_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is AssetBrowserEntry { Asset: not null } entry) { _selectedAssetId = entry.Asset.Id; RefreshInspector(); } }
    private static bool IsSupportedImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";
    private static string ParentAssetPath(string path) { path = path.Replace('\\', '/').Trim('/'); var index = path.LastIndexOf('/'); return index < 0 ? "Assets" : path[..index]; }
    private string? Prompt(string title, string value) { var box = new TextBox { Text = value, Margin = new Thickness(10) }; var ok = new System.Windows.Controls.Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(5) }; var cancel = new System.Windows.Controls.Button { Content = "Cancel", IsCancel = true, Width = 80, Margin = new Thickness(5) }; var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right }; buttons.Children.Add(ok); buttons.Children.Add(cancel); var panel = new DockPanel(); DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); panel.Children.Add(box); var dialog = new Window { Owner = this, Title = title, Width = 360, Height = 140, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Content = panel }; ok.Click += (_, _) => dialog.DialogResult = true; return dialog.ShowDialog() == true ? box.Text : null; }

    private void Hierarchy_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HierarchyList.SelectedItem is not GameObject item || _selectedId == item.Id) { UpdateCommandStates(); return; } _selectedAssetId = null; _selectedId = item.Id; UpdateSelectionVisuals(); RefreshInspector(); UpdateCommandStates(); StatusText.Text = $"Selected: {item.Name}";
    }

    private void Hierarchy_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _hierarchyDragStart = e.GetPosition(HierarchyList); _hierarchyDragId = FindListItem(e.OriginalSource as DependencyObject)?.DataContext is GameObject item ? item.Id : null;
    }
    private void Hierarchy_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _hierarchyDragId is not Guid id) return; var point = e.GetPosition(HierarchyList);
        if (Math.Abs(point.X - _hierarchyDragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - _hierarchyDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        System.Windows.DragDrop.DoDragDrop(HierarchyList, id, WpfDragDropEffects.Move); _hierarchyDragId = null; ClearDropIndicator();
    }
    private void Hierarchy_DragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetData(typeof(AssetDragPayload)) is AssetDragPayload { IsFolder: false } assetPayload && _project.Assets.Any(x => x.Id == assetPayload.Id)) { ClearDropIndicator(); e.Effects = WpfDragDropEffects.Copy; e.Handled = true; return; }
        if (!e.Data.GetDataPresent(typeof(Guid))) { e.Effects = WpfDragDropEffects.None; return; }
        var container = FindListItem(e.OriginalSource as DependencyObject); ClearDropIndicator();
        if (container is null) _dropInsertionIndex = _project.Scene.Objects.Count;
        else
        {
            var index = HierarchyList.ItemContainerGenerator.IndexFromContainer(container); var below = e.GetPosition(container).Y > container.ActualHeight / 2; _dropInsertionIndex = index + (below ? 1 : 0);
            container.BorderBrush = Brushes.Gold; container.BorderThickness = below ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0); _dropIndicator = container;
        }
        e.Effects = WpfDragDropEffects.Move; e.Handled = true;
    }
    private void Hierarchy_DragLeave(object sender, WpfDragEventArgs e) { if (!HierarchyList.IsMouseOver) ClearDropIndicator(); }
    private void Hierarchy_Drop(object sender, WpfDragEventArgs e)
    {
        ClearDropIndicator(); if (e.Data.GetData(typeof(AssetDragPayload)) is AssetDragPayload { IsFolder: false } payload && _project.Assets.FirstOrDefault(x => x.Id == payload.Id) is { } asset) { var created = AssetSceneDropService.CreateImage(_sceneEditor, asset); _selectedAssetId = null; _selectedId = created.Id; SetDirty(true); RefreshAll($"Added {asset.Name} from Assets"); e.Handled = true; return; }
        if (e.Data.GetData(typeof(Guid)) is not Guid id || !_sceneEditor.Reorder(id, _dropInsertionIndex)) return;
        _selectedId = id; SetDirty(true); RefreshAll("Z-order changed"); e.Handled = true;
    }
    private void ClearDropIndicator() { if (_dropIndicator is not null) { _dropIndicator.BorderBrush = null; _dropIndicator.BorderThickness = new Thickness(0); _dropIndicator = null; } }
    private static WpfListBoxItem? FindListItem(DependencyObject? source) { while (source is not null && source is not WpfListBoxItem) source = VisualTreeHelper.GetParent(source); return source as WpfListBoxItem; }

    private void RefreshAll(string? status = null)
    {
        HierarchyList.ItemsSource = null; HierarchyList.ItemsSource = _project.Scene.Objects;
        if (_selectedId is Guid id) HierarchyList.SelectedItem = _project.Scene.Objects.FirstOrDefault(x => x.Id == id);
        SceneCanvas.Width = _project.Resolution.Width; SceneCanvas.Height = _project.Resolution.Height;
        UpdateBaseFitScale(); RefreshCanvas(); RefreshInspector(); UpdateCommandStates();
        RefreshAssetBrowser();
        if (status is not null) StatusText.Text = status; UpdateTitle();
    }

    private void UpdateCommandStates()
    {
        UndoButton.IsEnabled = UndoMenuItem.IsEnabled = _sceneEditor.CanUndo; RedoButton.IsEnabled = RedoMenuItem.IsEnabled = _sceneEditor.CanRedo;
        var index = _selectedId is Guid id ? _project.Scene.Objects.FindIndex(item => item.Id == id) : -1;
        MoveUpButton.IsEnabled = index > 0;
        MoveDownButton.IsEnabled = index >= 0 && index < _project.Scene.Objects.Count - 1;
    }

    private void RefreshCanvas()
    {
        SceneCanvas.Children.Clear(); _widgetPreviews.Clear(); _objectVisuals.Clear(); _transformHandles.Clear(); _rotationGuide = null;
        foreach (var item in _project.Scene.Objects.Where(x => x.Enabled))
        {
            FrameworkElement content;
            var imageComponent = item.GetComponent<ImageComponent>();
            if (imageComponent is { Enabled: true })
            {
                var reference = imageComponent.AssetId != Guid.Empty ? imageComponent.AssetId.ToString() : imageComponent.AssetPath;
                if (_archive.TryResolveAsset(_project, reference, out var path)) content = new System.Windows.Controls.Image { Source = LoadBitmapCached(path), Stretch = Stretch.Fill };
                else content = new Border { Background = Brushes.DarkRed, Child = new TextBlock { Text = "⚠ Missing\nAsset", Foreground = Brushes.White, TextAlignment = System.Windows.TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            }
            else if (TryCreateWidgetPreview(item, out var preview)) { content = preview; _widgetPreviews[item.Id] = preview; }
            else continue;
            var t = item.Transform; var border = new Border
            {
                Width = Math.Max(1, t.Size.X), Height = Math.Max(1, t.Size.Y), Child = content, Opacity = Math.Clamp(t.Opacity, 0, 1),
                BorderBrush = item.Id == _selectedId ? Brushes.Gold : Brushes.Transparent, BorderThickness = item.Id == _selectedId ? new Thickness(3) : new Thickness(0),
                RenderTransformOrigin = new WpfPoint(.5, .5), Tag = item.Id, Cursor = Cursors.SizeAll
            };
            var transforms = new TransformGroup(); transforms.Children.Add(new ScaleTransform(t.Scale.X, t.Scale.Y)); transforms.Children.Add(new RotateTransform(t.Rotation)); border.RenderTransform = transforms;
            Canvas.SetLeft(border, t.Position.X); Canvas.SetTop(border, t.Position.Y); border.MouseLeftButtonDown += CanvasObject_MouseDown; SceneCanvas.Children.Add(border); _objectVisuals[item.Id] = border;
            if (_profilingEnabled) _dragProfiler.VisualCreated();
        }
        CreateTransformHandles(); UpdateSelectionVisuals();
        if (_profilingEnabled) _dragProfiler.CanvasRebuilt();
    }

    private void UpdateWidgetPreviews()
    {
        var now = DateTime.Now;
        foreach (var (id, preview) in _widgetPreviews)
        {
            var item = _project.Scene.Objects.FirstOrDefault(x => x.Id == id); if (item is null) continue;
            if (item.GetComponent<ClockComponent>() is { Enabled: true } clock) preview.Text = WidgetFormatter.Clock(clock, now);
            else if (item.GetComponent<DateComponent>() is { Enabled: true } date) preview.Text = WidgetFormatter.Date(date, now);
        }
    }

    private void CanvasObject_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Guid id } || _project.Scene.Objects.FirstOrDefault(x => x.Id == id) is not { } item) return;
        _selectedAssetId = null; _selectedId = id; BeginTransform(item, TransformOperation.Move, e.GetPosition(SceneCanvas)); HierarchyList.SelectedItem = item; UpdateSelectionVisuals(); RefreshInspector(); UpdateCommandStates(); StatusText.Text = $"Selected: {item.Name}"; e.Handled = true;
    }
    private void TransformHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TransformOperation operation } || Selected is not { } item) return; BeginTransform(item, operation, e.GetPosition(SceneCanvas)); e.Handled = true;
    }
    private void BeginTransform(GameObject item, TransformOperation operation, WpfPoint point)
    {
        _dragging = true; _activeTransformOperation = operation; _dragBefore = _sceneEditor.Capture(); _transformTool.Begin(item, operation, new Vector2((float)point.X, (float)point.Y)); SceneCanvas.CaptureMouse();
    }
    private void SceneCanvas_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return; var point = e.GetPosition(SceneCanvas); var modifiers = TransformModifiers.None; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= TransformModifiers.Alt; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= TransformModifiers.Control;
        ProcessTransformMove(new Vector2((float)point.X, (float)point.Y), modifiers); e.Handled = true;
    }
    private void ProcessTransformMove(Vector2 point, TransformModifiers modifiers)
    {
        if (!_profilingEnabled) { _transformTool.Update(point, modifiers); UpdateSelectedVisual(); RefreshTransformInspector(); return; }
        var allocated = GC.GetAllocatedBytesForCurrentThread(); var total = Stopwatch.GetTimestamp(); var stage = total; _transformTool.Update(point, modifiers); var transform = Stopwatch.GetTimestamp() - stage;
        stage = Stopwatch.GetTimestamp(); UpdateSelectedVisual(); var canvas = Stopwatch.GetTimestamp() - stage; stage = Stopwatch.GetTimestamp(); RefreshTransformInspector(); var inspector = Stopwatch.GetTimestamp() - stage;
        _dragProfiler.Record(Stopwatch.GetTimestamp() - total, transform, canvas, inspector, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
    private void SceneCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return; _dragging = false; SceneCanvas.ReleaseMouseCapture(); _transformTool.End(); var changed = _dragBefore is not null && _sceneEditor.CommitExternalChange(_dragBefore); _dragBefore = null;
        if (changed) SetDirty(true); RefreshAll(changed ? "Transform updated" : "Object selected"); e.Handled = true;
    }
    private void SceneCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != SceneCanvas || _dragging) return; ClearSelection();
    }
    private void ClearSelection()
    {
        _selectedAssetId = null; _selectedId = null; AssetList.SelectedItem = null; HierarchyList.SelectedItem = null; UpdateSelectionVisuals(); RefreshInspector(); UpdateCommandStates(); StatusText.Text = "Selection cleared";
    }

    private void CreateTransformHandles()
    {
        _rotationGuide = new Line { Stroke = Brushes.Gold, IsHitTestVisible = false, Visibility = Visibility.Collapsed }; SceneCanvas.Children.Add(_rotationGuide);
        foreach (var operation in new[] { TransformOperation.TopLeft, TransformOperation.TopRight, TransformOperation.BottomLeft, TransformOperation.BottomRight, TransformOperation.Rotate })
        {
            var cursor = operation switch { TransformOperation.Rotate => Cursors.Hand, TransformOperation.TopRight or TransformOperation.BottomLeft => Cursors.SizeNESW, _ => Cursors.SizeNWSE };
            var handle = new Ellipse { Fill = operation == TransformOperation.Rotate ? Brushes.Orange : Brushes.White, Stroke = Brushes.Gold, Tag = operation, Cursor = cursor, Visibility = Visibility.Collapsed };
            handle.MouseLeftButtonDown += TransformHandle_MouseDown; _transformHandles[operation] = handle; SceneCanvas.Children.Add(handle);
        }
    }
    private void UpdateSelectionVisuals()
    {
        foreach (var (id, visual) in _objectVisuals) { var selected = id == _selectedId; visual.BorderBrush = selected ? Brushes.Gold : Brushes.Transparent; visual.BorderThickness = selected ? new Thickness(3 / ViewportActualScale) : new Thickness(0); }
        UpdateSelectionOverlay(Selected);
    }
    private void UpdateSelectedVisual()
    {
        if (Selected is not { } item || !_objectVisuals.TryGetValue(item.Id, out var visual)) return; var t = item.Transform;
        visual.Width = Math.Max(1, t.Size.X); visual.Height = Math.Max(1, t.Size.Y); visual.Opacity = Math.Clamp(t.Opacity, 0, 1); Canvas.SetLeft(visual, t.Position.X); Canvas.SetTop(visual, t.Position.Y);
        if (visual.RenderTransform is TransformGroup group && group.Children.Count == 2) { ((ScaleTransform)group.Children[0]).ScaleX = t.Scale.X; ((ScaleTransform)group.Children[0]).ScaleY = t.Scale.Y; ((RotateTransform)group.Children[1]).Angle = t.Rotation; }
        UpdateSelectionOverlay(item);
    }
    private void UpdateSelectionOverlay(GameObject? item)
    {
        var visible = item is not null && _objectVisuals.ContainsKey(item.Id); if (_rotationGuide is not null) _rotationGuide.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; foreach (var handle in _transformHandles.Values) handle.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; if (!visible || item is null) return;
        var handleSize = 14 / ViewportActualScale; var handleRadius = handleSize / 2; var stroke = 2 / ViewportActualScale; var rotationDistance = 35 / ViewportActualScale;
        _rotationGuide!.StrokeThickness = stroke; foreach (var handle in _transformHandles.Values) { handle.Width = handleSize; handle.Height = handleSize; handle.StrokeThickness = stroke; }
        var t = item.Transform; var center = new Vector2(t.Position.X + t.Size.X / 2, t.Position.Y + t.Size.Y / 2);
        var points = new Dictionary<TransformOperation, Vector2>
        {
            [TransformOperation.TopLeft] = Rotate(new(t.Position.X, t.Position.Y), center, t.Rotation),
            [TransformOperation.TopRight] = Rotate(new(t.Position.X + t.Size.X, t.Position.Y), center, t.Rotation),
            [TransformOperation.BottomLeft] = Rotate(new(t.Position.X, t.Position.Y + t.Size.Y), center, t.Rotation),
            [TransformOperation.BottomRight] = Rotate(new(t.Position.X + t.Size.X, t.Position.Y + t.Size.Y), center, t.Rotation),
            [TransformOperation.Rotate] = Rotate(new(center.X, t.Position.Y - (float)rotationDistance), center, t.Rotation)
        };
        var top = Rotate(new(center.X, t.Position.Y), center, t.Rotation); var rotation = points[TransformOperation.Rotate];
        _rotationGuide!.X1 = top.X; _rotationGuide.Y1 = top.Y; _rotationGuide.X2 = rotation.X; _rotationGuide.Y2 = rotation.Y;
        foreach (var (operation, point) in points)
        {
            var handle = _transformHandles[operation]; Canvas.SetLeft(handle, point.X - handleRadius); Canvas.SetTop(handle, point.Y - handleRadius);
        }
    }
    private static Vector2 Rotate(Vector2 point, Vector2 center, float degrees)
    {
        var angle = degrees * MathF.PI / 180; var x = point.X - center.X; var y = point.Y - center.Y;
        return new(center.X + x * MathF.Cos(angle) - y * MathF.Sin(angle), center.Y + x * MathF.Sin(angle) + y * MathF.Cos(angle));
    }

    private void RefreshInspector()
    {
        _updatingInspector = true; var item = Selected; var asset = _selectedAssetId is Guid assetId ? _project.Assets.FirstOrDefault(x => x.Id == assetId) : null; NoSelectionText.Visibility = item is null && asset is null ? Visibility.Visible : Visibility.Collapsed; InspectorPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible; AssetInspectorPanel.Visibility = asset is null ? Visibility.Collapsed : Visibility.Visible;
        if (asset is not null)
        {
            var info = AssetInspectorInfo.From(asset); AssetInspectorName.Text = info.Name; AssetInspectorDetails.Text = $"Name\n{info.Name}\n\nType\n{info.Type}\n\nPath\n{info.Path}\n\nResolution\n{info.Width} × {info.Height}\n\nFormat\n{info.Format}\n\nAlpha\n{(info.HasAlpha ? "Yes" : "No")}\n\nFile Size\n{info.FileSize:N0} bytes\n\nAsset ID\n{info.AssetId}";
            if (_assetManager.TryResolve(_project, asset.Id, out var path)) { AssetInspectorPreview.Source = LoadBitmapCached(path); MissingAssetInspectorText.Visibility = Visibility.Collapsed; } else { AssetInspectorPreview.Source = null; MissingAssetInspectorText.Visibility = Visibility.Visible; }
        }
        if (item is not null)
        {
            NameBox.Text = item.Name; Xbox.Text = F(item.Transform.Position.X); Ybox.Text = F(item.Transform.Position.Y); WidthBox.Text = F(item.Transform.Size.X); HeightBox.Text = F(item.Transform.Size.Y);
            RotationBox.Text = F(item.Transform.Rotation); OpacityBox.Text = F(item.Transform.Opacity * 100);
            var text = item.GetComponent<TextComponent>(); var clock = item.GetComponent<ClockComponent>(); var date = item.GetComponent<DateComponent>();
            TextInspectorPanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible; ClockInspectorPanel.Visibility = clock is null ? Visibility.Collapsed : Visibility.Visible; DateInspectorPanel.Visibility = date is null ? Visibility.Collapsed : Visibility.Visible;
            TextStyleInspectorPanel.Visibility = text is null && clock is null && date is null ? Visibility.Collapsed : Visibility.Visible;
            if (text is not null) TextContentBox.Text = text.Content;
            if (clock is not null) ClockFormatBox.Text = clock.Format;
            if (date is not null) { DateFormatBox.Text = date.Format; DateCultureBox.Text = date.Culture; }
            var style = WidgetStyle(item); if (style is not null) { FontFamilyBox.Text = style.FontFamily; FontSizeBox.Text = F(style.FontSize); TextColorBox.Text = ColorText(style.Color); TextAlignmentBox.Text = style.Alignment.ToString(); BoldBox.IsChecked = style.Bold; ItalicBox.IsChecked = style.Italic; UnderlineBox.IsChecked = style.Underline; }
        }
        _updatingInspector = false;
    }
    private void RefreshTransformInspector()
    {
        if (Selected is not { } item) return; _updatingInspector = true;
        if (_activeTransformOperation == TransformOperation.Move) { Xbox.Text = F(item.Transform.Position.X); Ybox.Text = F(item.Transform.Position.Y); }
        else if (_activeTransformOperation == TransformOperation.Rotate) RotationBox.Text = F(item.Transform.Rotation);
        else { Xbox.Text = F(item.Transform.Position.X); Ybox.Text = F(item.Transform.Position.Y); WidthBox.Text = F(item.Transform.Size.X); HeightBox.Text = F(item.Transform.Size.Y); }
        _updatingInspector = false;
    }
    private void Inspector_KeyDown(object sender, WpfKeyEventArgs e) { if (e.Key == Key.Enter) { Inspector_Commit(sender, e); Keyboard.ClearFocus(); e.Handled = true; } }
    private void Inspector_Commit(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || sender is not TextBox box || Selected is not { } item) return;
        if ((string?)box.Tag == "Name") { if (_sceneEditor.Rename(item.Id, box.Text)) { SetDirty(true); RefreshAll("Object renamed"); } return; }
        if ((string?)box.Tag == "TextContent") { WidgetChanged(_sceneEditor.UpdateComponent<TextComponent>(item.Id, x => x.Content = box.Text), "Text updated"); return; }
        if ((string?)box.Tag == "FontFamily") { WidgetChanged(UpdateWidgetStyle(item.Id, font: box.Text), "Font updated"); return; }
        if ((string?)box.Tag == "TextColor") { if (TryColor(box.Text, out var color)) WidgetChanged(UpdateWidgetStyle(item.Id, color: color), "Color updated"); else RefreshInspector(); return; }
        if (!float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) { RefreshInspector(); return; }
        if ((string?)box.Tag == "FontSize") { WidgetChanged(UpdateWidgetStyle(item.Id, size: Math.Max(1, value)), "Font size updated"); return; }
        var source = item.Transform; var changed = new Transform { Position = source.Position, Size = source.Size, Scale = source.Scale, Rotation = source.Rotation, Opacity = source.Opacity };
        switch ((string?)box.Tag)
        {
            case "X": changed.Position = new(value, changed.Position.Y); break; case "Y": changed.Position = new(changed.Position.X, value); break;
            case "Width": changed.Size = new(Math.Max(1, value), changed.Size.Y); break; case "Height": changed.Size = new(changed.Size.X, Math.Max(1, value)); break;
            case "Rotation": changed.Rotation = value; break; case "Opacity": changed.Opacity = Math.Clamp(value / 100, 0, 1); break; default: return;
        }
        if (_sceneEditor.SetTransform(item.Id, changed)) { SetDirty(true); RefreshAll($"Updated {box.Tag}"); }
    }

    private void WidgetCombo_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item) return;
        bool changed = sender switch
        {
            WpfComboBox box when box == ClockFormatBox => _sceneEditor.UpdateComponent<ClockComponent>(item.Id, x => x.Format = ComboValue(box)),
            WpfComboBox box when box == DateFormatBox => _sceneEditor.UpdateComponent<DateComponent>(item.Id, x => x.Format = ComboValue(box)),
            WpfComboBox box when box == DateCultureBox => _sceneEditor.UpdateComponent<DateComponent>(item.Id, x => x.Culture = ComboValue(box)),
            WpfComboBox box when box == TextAlignmentBox && WidgetFormatter.TryParseAlignment(ComboValue(box), out var alignment) => UpdateWidgetStyle(item.Id, alignment: alignment),
            _ => false
        };
        WidgetChanged(changed, "Widget updated");
    }
    private void TextStyleCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item) return;
        WidgetChanged(UpdateWidgetStyle(item.Id, bold: BoldBox.IsChecked == true, italic: ItalicBox.IsChecked == true, underline: UnderlineBox.IsChecked == true), "Text style updated");
    }

    private static string ComboValue(WpfComboBox box) => box.SelectedItem is WpfComboBoxItem item ? item.Content?.ToString() ?? string.Empty : box.Text;

    private void WidgetChanged(bool changed, string status) { if (!changed) return; SetDirty(true); RefreshAll(status); }
    private bool UpdateWidgetStyle(Guid id, string? font = null, float? size = null, RgbaColor? color = null, MawgliWallpaper.Core.TextAlignment? alignment = null, bool? bold = null, bool? italic = null, bool? underline = null)
    {
        void Apply(TextStyle style) { if (font is not null) style.FontFamily = font; if (size is not null) style.FontSize = size.Value; if (color is not null) style.Color = color.Value; if (alignment is not null) style.Alignment = alignment.Value; if (bold is not null) style.Bold = bold.Value; if (italic is not null) style.Italic = italic.Value; if (underline is not null) style.Underline = underline.Value; }
        if (Selected?.GetComponent<TextComponent>() is not null) return _sceneEditor.UpdateComponent<TextComponent>(id, x => Apply(x.Style));
        if (Selected?.GetComponent<ClockComponent>() is not null) return _sceneEditor.UpdateComponent<ClockComponent>(id, x => Apply(x.Style));
        if (Selected?.GetComponent<DateComponent>() is not null) return _sceneEditor.UpdateComponent<DateComponent>(id, x => Apply(x.Style));
        return false;
    }

    private static TextStyle? WidgetStyle(GameObject item)
    {
        if (item.GetComponent<TextComponent>() is { } text) return text.Style;
        if (item.GetComponent<ClockComponent>() is { } clock) return clock.Style;
        if (item.GetComponent<DateComponent>() is { } date) return date.Style;
        return null;
    }

    private static bool TryCreateWidgetPreview(GameObject item, out TextBlock preview)
    {
        string? value = null; var style = WidgetStyle(item);
        if (item.GetComponent<TextComponent>() is { Enabled: true } text) value = text.Content;
        else if (item.GetComponent<ClockComponent>() is { Enabled: true } clock) value = WidgetFormatter.Clock(clock, DateTime.Now);
        else if (item.GetComponent<DateComponent>() is { Enabled: true } date) value = WidgetFormatter.Date(date, DateTime.Now);
        if (value is null || style is null) { preview = null!; return false; }
        var color = style.Color;
        preview = new TextBlock { Text = value, FontFamily = new WpfFontFamily(string.IsNullOrWhiteSpace(style.FontFamily) ? "Segoe UI" : style.FontFamily), FontSize = Math.Max(1, style.FontSize), FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal, TextDecorations = style.Underline ? System.Windows.TextDecorations.Underline : null, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B)), TextAlignment = style.Alignment switch { MawgliWallpaper.Core.TextAlignment.Left => System.Windows.TextAlignment.Left, MawgliWallpaper.Core.TextAlignment.Right => System.Windows.TextAlignment.Right, _ => System.Windows.TextAlignment.Center }, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        return true;
    }
    private static string ColorText(RgbaColor color) => color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    private static bool TryColor(string value, out RgbaColor color)
    {
        color = RgbaColor.White; var text = value.Trim().TrimStart('#');
        if (text.Length is not (6 or 8) || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)) return false;
        color = text.Length == 6 ? new((byte)(parsed >> 16), (byte)(parsed >> 8), (byte)parsed) : new((byte)(parsed >> 16), (byte)(parsed >> 8), (byte)parsed, (byte)(parsed >> 24)); return true;
    }

    private void Window_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Space && !_dragging && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase) { _spacePanActive = true; if (!_panning) PreviewViewport.Cursor = Cursors.Hand; e.Handled = true; return; }
        if (e.Key == Key.F3) { _profilingEnabled = !_profilingEnabled; PerformanceOverlay.Visibility = _profilingEnabled ? Visibility.Visible : Visibility.Collapsed; if (_profilingEnabled) _dragProfiler.Reset(); e.Handled = true; return; }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key == Key.D0 || e.Key == Key.NumPad0) { SetViewportZoom(100); e.Handled = true; }
            else if (e.Key == Key.Z) { Undo(); e.Handled = true; } else if (e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.D) { Duplicate_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.N) { New_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.O) { Load_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { SaveProjectAs(); e.Handled = true; }
            else if (e.Key == Key.S) { SaveProject(); e.Handled = true; }
        }
        else if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox)) { Delete_Click(sender, e); e.Handled = true; }
    }
    private void Window_KeyUp(object sender, WpfKeyEventArgs e) { if (e.Key == Key.Space) { _spacePanActive = false; if (!_panning) PreviewViewport.Cursor = Cursors.Arrow; e.Handled = true; } }

    private void KeyboardShortcuts_Click(object sender, RoutedEventArgs e) => OpenHelpDocument("KeyboardShortcuts.txt");
    private void UserGuide_Click(object sender, RoutedEventArgs e) => OpenHelpDocument("UserGuide.txt");
    private void OpenHelpDocument(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Help", fileName);
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception exception) { MessageBox.Show($"Unable to open help document.\n\n{exception.Message}", "Mawgli Wallpaper", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void About_Click(object sender, RoutedEventArgs e)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        MessageBox.Show($"Mawgli Wallpaper Editor\nVersion {version}\n\nCreate and preview interactive desktop wallpaper scenes.", "About Mawgli Wallpaper", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveProject()) return; var runtime = RuntimePath(); using (var stop = Process.Start(new ProcessStartInfo(runtime) { UseShellExecute = false, ArgumentList = { "--shutdown" } })) stop?.WaitForExit(5000);
        var start = new ProcessStartInfo(runtime) { UseShellExecute = false, ArgumentList = { "--wallpaper", "--project", _projectPath! } };
        if (MonitorSelector.SelectedItem is MonitorChoice { DeviceName: not null } monitor) { start.ArgumentList.Add("--monitor"); start.ArgumentList.Add(monitor.DeviceName); }
        Process.Start(start); StatusText.Text = "Wallpaper applied by explicit user request.";
    }
    private void Disable_Click(object sender, RoutedEventArgs e) { var start = new ProcessStartInfo(RuntimePath()) { UseShellExecute = false, ArgumentList = { "--shutdown" } }; Process.Start(start); StatusText.Text = "Wallpaper disable requested."; }

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true; var result = MessageBox.Show("Save changes?", "Mawgli Wallpaper", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result switch { MessageBoxResult.Yes => SaveProject(), MessageBoxResult.No => true, _ => false };
    }
    private void Window_Closing(object? sender, CancelEventArgs e) { if (!ConfirmDiscard()) e.Cancel = true; else { _widgetTimer.Stop(); CompositionTarget.Rendering -= CompositionTarget_Rendering; _loaded?.Dispose(); } }
    private void CompositionTarget_Rendering(object? sender, EventArgs e) { if (_profilingEnabled) _dragProfiler.FrameRendered(); }
    private void UpdatePerformanceOverlay()
    {
        if (!_profilingEnabled) return; var value = _dragProfiler.Snapshot();
        PerformanceText.Text = $"EDITOR DRAG PROFILE (F3)\nMouseMove: {value.MouseMoveHz:F1} Hz ({value.MouseMoves})\nHandler: {value.AverageHandlerMs:F3} ms avg / {value.MaxHandlerMs:F3} max\nTransform: {value.AverageTransformMs:F4} ms\nCanvas incremental: {value.AverageCanvasMs:F3} ms\nInspector: {value.AverageInspectorMs:F3} ms\nAlloc: {value.AverageAllocatedBytes:N0} B/event\nGC: {value.Gen0Collections}/{value.Gen1Collections}/{value.Gen2Collections}\nRebuilds/visuals/bitmaps: {value.CanvasRebuilds}/{value.VisualsCreated}/{value.BitmapLoads}\nLayoutUpdated: {value.LayoutUpdates}\nWPF FPS/frame: {value.RenderFps:F1} / {value.AverageFrameIntervalMs:F2} ms\nDirectX Editor loop: none";
    }

    private async Task RunAutomatedDiagnosticsAsync(string outputPath)
    {
        _profilingEnabled = true; var results = new List<object>(); var tempImage = Path.Combine(Path.GetTempPath(), $"mawgli-profile-{Guid.NewGuid():N}.bmp");
        using (var bitmap = new System.Drawing.Bitmap(64, 64)) bitmap.Save(tempImage);
        try
        {
            _project = _archive.CreateProject("Pan regression"); _sceneEditor = new(_project.Scene); var panSelection = _sceneEditor.AddText(); _selectedId = panSelection.Id; RefreshAll();
            var sceneBeforePan = JsonSerializer.Serialize(_project.Scene); var undoBeforePan = _sceneEditor.CanUndo; var redoBeforePan = _sceneEditor.CanRedo;
            foreach (var panZoom in new[] { 50, 100, 200 })
            {
                SetViewportZoom(panZoom); ViewportPanTransform.X = 0; ViewportPanTransform.Y = 0; _dragProfiler.Reset(); BeginPan(new(10, 20)); UpdatePan(new(110, 95)); EndPan(); var panMetrics = _dragProfiler.Snapshot();
                if (ViewportPanTransform.X != 100 || ViewportPanTransform.Y != 75) throw new InvalidOperationException($"Viewport pan speed changed at {panZoom}% zoom.");
                if (_selectedId != panSelection.Id) throw new InvalidOperationException("Viewport pan changed selection.");
                if (panMetrics.CanvasRebuilds != 0 || panMetrics.VisualsCreated != 0 || panMetrics.BitmapLoads != 0) throw new InvalidOperationException("Viewport pan rebuilt canvas visuals or reloaded a bitmap.");
                if (JsonSerializer.Serialize(_project.Scene) != sceneBeforePan || _sceneEditor.CanUndo != undoBeforePan || _sceneEditor.CanRedo != redoBeforePan) throw new InvalidOperationException("Viewport pan changed scene or undo state.");
            }
            ClearSelection(); if (_selectedId is not null || JsonSerializer.Serialize(_project.Scene) != sceneBeforePan || _sceneEditor.CanUndo != undoBeforePan || _sceneEditor.CanRedo != redoBeforePan) throw new InvalidOperationException("Empty-area deselection changed scene or undo state.");
            var sceneBeforeZoom = JsonSerializer.Serialize(_project.Scene);
            ZoomBox.Text = "20%"; CommitZoomText(); if (_viewportZoomPercent != 50) throw new InvalidOperationException("Viewport zoom minimum clamp failed."); ZoomBox.Text = "500"; CommitZoomText(); if (_viewportZoomPercent != 250) throw new InvalidOperationException("Viewport zoom maximum clamp failed."); ZoomBox.Text = "137"; CommitZoomText(); if (_viewportZoomPercent != 137) throw new InvalidOperationException("Viewport zoom manual value failed.");
            SetViewportZoom(100); ChangeViewportZoomByWheel(120); if (_viewportZoomPercent != 110) throw new InvalidOperationException("Viewport wheel-up step failed."); ChangeViewportZoomByWheel(-120); if (_viewportZoomPercent != 100) throw new InvalidOperationException("Viewport wheel-down step failed.");
            if (JsonSerializer.Serialize(_project.Scene) != sceneBeforeZoom) throw new InvalidOperationException("Viewport zoom changed scene data.");
            var operations = new (string Name, TransformOperation Operation, TransformModifiers Modifiers)[] { ("Move", TransformOperation.Move, TransformModifiers.None), ("Resize", TransformOperation.BottomRight, TransformModifiers.None), ("AltResize", TransformOperation.BottomRight, TransformModifiers.Alt), ("CtrlResize", TransformOperation.BottomRight, TransformModifiers.Control), ("AltCtrlResize", TransformOperation.BottomRight, TransformModifiers.Alt | TransformModifiers.Control), ("RotateSnap", TransformOperation.Rotate, TransformModifiers.None) };
            foreach (var zoom in new[] { 50, 75, 100, 150, 200, 250 }) foreach (var kind in new[] { "Image", "Text", "Clock", "Date" }) foreach (var count in new[] { 1, 3, 10, 50 }) foreach (var operation in operations) foreach (var mode in new[] { "Burst", "Paced" })
            {
                _project = _archive.CreateProject($"Profile {kind} {count}"); _sceneEditor = new(_project.Scene); _selectedId = null;
                for (var index = 0; index < count; index++)
                {
                    GameObject item = kind switch { "Image" => _sceneEditor.AddImage(_archive.ImportAsset(_project, tempImage), $"Image {index}", new(256, 256)), "Text" => _sceneEditor.AddText(), "Clock" => _sceneEditor.AddClock(), _ => _sceneEditor.AddDate() };
                    item.Transform.Position = new(20 + index * 35, 20 + index * 25); _selectedId = item.Id;
                }
                SetViewportZoom(zoom); RefreshAll(); var selected = Selected!; _activeTransformOperation = operation.Operation; var center = new Vector2(selected.Transform.Position.X + selected.Transform.Size.X / 2, selected.Transform.Position.Y + selected.Transform.Size.Y / 2); var start = operation.Operation == TransformOperation.Rotate ? new Vector2(center.X + 100, center.Y) : operation.Operation == TransformOperation.Move ? Vector2.Zero : new Vector2(selected.Transform.Position.X + selected.Transform.Size.X, selected.Transform.Position.Y + selected.Transform.Size.Y);
                _transformTool.Begin(selected, operation.Operation, start); _dragProfiler.Reset(); var samples = mode == "Burst" ? 120 : 40;
                for (var sample = 0; sample < samples; sample++)
                {
                    Vector2 point; if (operation.Operation == TransformOperation.Rotate) { var radians = (80 + sample * .5f) * MathF.PI / 180; point = new(center.X + 100 * MathF.Cos(radians), center.Y + 100 * MathF.Sin(radians)); } else point = new(start.X + sample * 1.5f, start.Y + sample);
                    ProcessTransformMove(point, operation.Modifiers); if (mode == "Paced") await Dispatcher.Yield(DispatcherPriority.Render);
                }
                _transformTool.End(); var metrics = _dragProfiler.Snapshot(); if (metrics.CanvasRebuilds != 0 || metrics.VisualsCreated != 0 || metrics.BitmapLoads != 0) throw new InvalidOperationException($"Incremental drag regression: rebuilds={metrics.CanvasRebuilds}, visuals={metrics.VisualsCreated}, bitmaps={metrics.BitmapLoads}.");
                results.Add(new { Zoom = zoom, Kind = kind, ObjectCount = count, Operation = operation.Name, Mode = mode, Metrics = metrics });
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!); File.WriteAllText(outputPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally { if (File.Exists(tempImage)) File.Delete(tempImage); _dirty = false; Close(); }
    }
    private void SetDirty(bool value) { _dirty = value; DirtyText.Text = value ? "Unsaved *" : "Saved"; UpdateTitle(); }
    private void UpdateTitle() => Title = $"Mawgli Wallpaper Editor — {_project.Name}{(_dirty ? " *" : string.Empty)}";
    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string FriendlyName(string value) => string.IsNullOrWhiteSpace(value) ? "Image" : char.ToUpperInvariant(value[0]) + value[1..];
    private static BitmapImage LoadBitmap(string path) { var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(path); image.EndInit(); image.Freeze(); return image; }
    private BitmapSource LoadBitmapCached(string path) { if (_bitmapCache.TryGetValue(path, out var cached)) return cached; var image = LoadBitmap(path); _bitmapCache[path] = image; if (_profilingEnabled) _dragProfiler.BitmapLoaded(); return image; }
    private static string RuntimePath() => Path.Combine(AppContext.BaseDirectory, "MawgliWallpaper.Runtime.exe");
    private sealed record MonitorChoice(string Label, string? DeviceName);
    private sealed record AssetDragPayload(Guid Id, bool IsFolder);
    private sealed record AssetBrowserEntry(Asset? Asset, AssetFolder? Folder, BitmapSource? Thumbnail, string Icon, string Name, string Location, double Indent, bool IsFolder, bool HasChildren, bool IsExpanded)
    {
        public static AssetBrowserEntry ForFolder(AssetFolder folder, int depth, bool hasChildren, bool isExpanded) => new(null, folder, null, "📁", folder.Name, string.Empty, depth * 16, true, hasChildren, isExpanded);
        public static AssetBrowserEntry ForAsset(Asset asset, BitmapSource? thumbnail, int depth, string location) => new(asset, null, thumbnail, string.Empty, asset.Name, location, depth * 16, false, false, false);
    }
}
