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
    private TextBox? _ignoredInspectorCommit;
    private bool _dragging;
    private bool _transformEditingStarted;
    private Vector2 _transformPointerStart;
    private Scene? _dragBefore;
    private readonly TransformTool _transformTool = new();
    private readonly DispatcherTimer _widgetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<Guid, TextBlock> _widgetPreviews = [];
    private readonly Dictionary<Guid, Border> _objectVisuals = [];
    private readonly InteractionInputController _interactionInput = new();
    private readonly Dictionary<string, BitmapSource> _bitmapCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly AssetCache<BitmapSource> _assetBitmapCache = new();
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
        if (e.ChangedButton == MouseButton.Left && _spacePanActive || e.ChangedButton == MouseButton.Middle && InteractionPreviewButton.IsChecked!=true)
        {
            BeginPan(e.GetPosition(PreviewViewport)); e.Handled = true; return;
        }
        if (ProcessInteractionDown(e)) { e.Handled=true; return; }
        if (e.ChangedButton == MouseButton.Left && ReferenceEquals(e.OriginalSource, PreviewViewport)) { ClearSelection(); e.Handled = true; }
    }
    private void PreviewViewport_MouseMove(object sender, WpfMouseEventArgs e) { if (_panning) { UpdatePan(e.GetPosition(PreviewViewport)); e.Handled = true; return; } if (ProcessInteractionMove(e)) e.Handled=true; }
    private void PreviewViewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning && e.ChangedButton is MouseButton.Middle or MouseButton.Left) { EndPan(); e.Handled=true; return; } if (ProcessInteractionUp(e)) e.Handled=true;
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
        if (!ConfirmDiscard()) return; _loaded?.Dispose(); _loaded = null; ClearBitmapCaches(); _projectPath = null; _selectedId = null; _selectedAssetId = null; _assetFolderPath = "Assets";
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
        var asset = new AssetHistoryService(_sceneEditor,_assetManager,_project).ImportImage(path, action, folderPath); if (asset is not null) { _assetBitmapCache.Remove(asset.Id); _bitmapCache.Remove(path); SetDirty(true); RefreshAssetBrowser(); UpdateCommandStates(); StatusText.Text = $"Imported asset: {asset.Name}"; } return asset;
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
        SetDirty(true); if (_sceneEditor.LastChangeWasExternal) { RefreshAssetBrowser(); RefreshInspector(); UpdateCommandStates(); StatusText.Text = "Undo"; } else RefreshAll("Undo");
    }
    private void Redo() { if (!_sceneEditor.Redo()) return; if (_selectedId is Guid id && _project.Scene.Objects.All(x => x.Id != id)) _selectedId = null; SetDirty(true); if (_sceneEditor.LastChangeWasExternal) { RefreshAssetBrowser(); RefreshInspector(); UpdateCommandStates(); StatusText.Text = "Redo"; } else RefreshAll("Redo"); }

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
        if (!ConfirmDiscard()) return; _loaded?.Dispose(); _loaded = null; ClearBitmapCaches(); _projectPath = null; _selectedId = null; _selectedAssetId = null; _assetFolderPath = "Assets";
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene); SetDirty(false); RefreshAll("Project closed");
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; var dialog = new OpenFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp" }; if (dialog.ShowDialog() != true) return;
        var next = _archive.Load(dialog.FileName); _loaded?.Dispose(); ClearBitmapCaches(); _loaded = next; _project = next.Project; _sceneEditor = new(_project.Scene); _projectPath = dialog.FileName; _selectedAssetId = null; _assetFolderPath = "Assets";
        _selectedId = _project.Scene.Objects.FirstOrDefault()?.Id; SetDirty(false); RefreshAll($"Loaded: {_project.Name}");
    }

    private void RefreshAssetBrowser()
    {
        if (!_assetFolderPath.Equals("Assets", StringComparison.OrdinalIgnoreCase) && !_project.AssetFolders.Any(x => x.RelativePath.Equals(_assetFolderPath, StringComparison.OrdinalIgnoreCase))) _assetFolderPath = "Assets";
        _expandedAssetFolders.RemoveWhere(id => _project.AssetFolders.FirstOrDefault(x => x.Id == id) is not { } folder || !AssetTreeBuilder.HasChildren(_project, folder));
        var search = AssetSearchBox.Text.Trim(); var entries = AssetTreeBuilder.Build(_project, _assetFolderPath, _expandedAssetFolders, search).Select(node =>
        {
            if (node.IsFolder) return AssetBrowserEntry.ForFolder(_project.AssetFolders.Single(x => x.Id == node.Id), node.Depth, node.HasChildren, node.IsExpanded);
            var asset = _project.Assets.Single(x => x.Id == node.Id); var resolved=_assetManager.TryResolve(_project,asset.Id,out _); asset.ImportStatus=resolved ? AssetImportStatus.Imported : AssetImportStatus.Missing; var folder = search.Length == 0 ? string.Empty : ParentAssetPath(asset.RelativePath)["Assets".Length..].Trim('/'); var details=$"{(resolved ? asset.Type : "⚠ Missing")} • Used by {_assetManager.UsageCount(_project,asset.Id)}"; var location=string.IsNullOrEmpty(folder) ? details : $"{folder} • {details}"; return AssetBrowserEntry.ForAsset(asset, AssetThumbnail(asset), node.Depth, location);
        }).ToList();
        AssetList.ItemsSource = entries; if (_selectedAssetId is Guid id) AssetList.SelectedItem = entries.FirstOrDefault(x => x.Asset?.Id == id); RefreshBreadcrumb();
    }
    private void RefreshBreadcrumb() { AssetBreadcrumb.Children.Clear(); var parts = _assetFolderPath.Split('/'); var path = string.Empty; foreach (var part in parts) { path = path.Length == 0 ? part : $"{path}/{part}"; var target = path; var button = new System.Windows.Controls.Button { Content = part, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(1) }; button.Click += (_, _) => { _assetFolderPath = target; AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); }; AssetBreadcrumb.Children.Add(button); if (part != parts[^1]) AssetBreadcrumb.Children.Add(new TextBlock { Text = "/", Margin = new Thickness(2), VerticalAlignment = VerticalAlignment.Center }); } }
    private BitmapSource? AssetThumbnail(Asset asset) { if (!_assetManager.TryResolve(_project, asset.Id, out var path)) return null; return LoadAssetBitmap(asset.Id,path); }
    private void AssetSearch_Changed(object sender, TextChangedEventArgs e) => RefreshAssetBrowser();
    private void AssetList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry { Asset: not null } entry) { _selectedAssetId = null; RefreshInspector(); RefreshTimeline(); return; } _selectedAssetId = entry.Asset.Id; _selectedId = null; HierarchyList.SelectedItem = null; UpdateSelectionVisuals(); RefreshInspector(); RefreshTimeline(); }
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
    private void FolderColor_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is not AssetBrowserEntry { Folder: not null } entry || sender is not MenuItem { CommandParameter: string value } || !Enum.TryParse<AssetFolderColor>(value, out var color) || entry.Folder.Color == color) return;
        var folder = entry.Folder; var previous = folder.Color; _sceneEditor.ExecuteExternalChange(() => _assetManager.SetFolderColor(_project, folder.Id, color), () => _assetManager.SetFolderColor(_project, folder.Id, previous)); SetDirty(true); RefreshAssetBrowser(); UpdateCommandStates(); StatusText.Text = $"Folder color: {color}";
    }
    private void OpenAssetEntry_Click(object sender, RoutedEventArgs e) => OpenSelectedAssetEntry();
    private void ReplaceAsset_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is not AssetBrowserEntry { Asset:not null } entry) return;
        var dialog=new OpenFileDialog { Filter="Static Images|*.png;*.jpg;*.jpeg;*.bmp" }; if (dialog.ShowDialog()!=true) return;
        if (!new AssetHistoryService(_sceneEditor,_assetManager,_project).Replace(entry.Asset.Id,dialog.FileName)) { MessageBox.Show("The replacement image could not be loaded.","Replace Asset",MessageBoxButton.OK,MessageBoxImage.Warning); return; }
        _assetBitmapCache.Remove(entry.Asset.Id); _bitmapCache.Clear(); SetDirty(true); RefreshAll($"Replaced asset: {entry.Asset.Name}"); UpdateCommandStates();
    }
    private void OpenSelectedAssetEntry() { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; if (entry.Folder is not null) { _assetFolderPath = entry.Folder.RelativePath; AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); return; } if (entry.Asset is null) return; if (AssetSearchBox.Text.Length > 0) { _assetFolderPath = ParentAssetPath(entry.Asset.RelativePath); AssetSearchBox.Text = string.Empty; RefreshAssetBrowser(); return; } if (_assetManager.TryResolve(_project, entry.Asset.Id, out var path)) new Window { Owner = this, Title = entry.Asset.Name, Width = 800, Height = 600, Background = Brushes.Black, Content = new System.Windows.Controls.Image { Source = LoadAssetBitmap(entry.Asset.Id,path), Stretch = Stretch.Uniform } }.ShowDialog(); }
    private void NewAssetFolder_Click(object sender, RoutedEventArgs e) { var parent = AssetList.SelectedItem is AssetBrowserEntry { Folder: not null } entry ? entry.Folder.RelativePath : _assetFolderPath; var name = Prompt("New Folder", "New Folder"); if (name is null) return; try { _assetManager.CreateFolder(_project, parent, name); SetDirty(true); RefreshAssetBrowser(); } catch (InvalidDataException error) { MessageBox.Show(error.Message, "New Folder", MessageBoxButton.OK, MessageBoxImage.Warning); } }
    private void RenameAssetEntry_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; var name = Prompt(entry.Folder is null ? "Rename Asset" : "Rename Folder", entry.Name); if (name is null) return; var changed = entry.Asset is not null ? _assetManager.Rename(_project, entry.Asset.Id, name) : _assetManager.RenameFolder(_project, entry.Folder!.Id, name); if (!changed) { MessageBox.Show("The name is invalid or already exists.", "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); return; } SetDirty(true); RefreshAssetBrowser(); RefreshInspector(); }
    private void DeleteAssetEntry_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is not AssetBrowserEntry entry) return; if (entry.Asset is not null) { var usages = _assetManager.UsageCount(_project, entry.Asset.Id); if (MessageBox.Show(usages > 0 ? $"This asset is used by {usages} objects.\n\nDelete anyway?" : "Delete this asset?", "Delete Asset", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return; new AssetHistoryService(_sceneEditor,_assetManager,_project).Delete(entry.Asset.Id); _assetBitmapCache.Remove(entry.Asset.Id); _selectedAssetId = null; UpdateCommandStates(); } else { var prefix = entry.Folder!.RelativePath + "/"; var assets = _project.Assets.Count(x => x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); var folders = _project.AssetFolders.Count(x => x.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); if (MessageBox.Show($"This folder contains {assets} assets and {folders} subfolders.\n\nDelete folder and all contents?", "Delete Folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return; _assetManager.DeleteFolder(_project, entry.Folder.Id); } _bitmapCache.Clear(); SetDirty(true); RefreshAll("Asset entry deleted"); }
    private void RevealAsset_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is AssetBrowserEntry { Asset: not null } entry && _assetManager.TryResolve(_project, entry.Asset.Id, out var path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
    private void AssetProperties_Click(object sender, RoutedEventArgs e) { if (AssetList.SelectedItem is AssetBrowserEntry { Asset: not null } entry) { _selectedAssetId = entry.Asset.Id; RefreshInspector(); } }
    private static bool IsSupportedImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";
    private static string ParentAssetPath(string path) { path = path.Replace('\\', '/').Trim('/'); var index = path.LastIndexOf('/'); return index < 0 ? "Assets" : path[..index]; }
    private string? Prompt(string title, string value) { var box = new TextBox { Text = value, Margin = new Thickness(10) }; var ok = new System.Windows.Controls.Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(5) }; var cancel = new System.Windows.Controls.Button { Content = "Cancel", IsCancel = true, Width = 80, Margin = new Thickness(5) }; var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right }; buttons.Children.Add(ok); buttons.Children.Add(cancel); var panel = new DockPanel(); DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); panel.Children.Add(box); var dialog = new Window { Owner = this, Title = title, Width = 360, Height = 140, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Content = panel }; ok.Click += (_, _) => dialog.DialogResult = true; return dialog.ShowDialog() == true ? box.Text : null; }

    private void Hierarchy_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HierarchyList.SelectedItem is not GameObject item || _selectedId == item.Id) { UpdateCommandStates(); return; } _selectedAssetId = null; _selectedId = item.Id; UpdateSelectionVisuals(); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text = $"Selected: {item.Name}";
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
        UpdateBaseFitScale(); RefreshCanvas(); RefreshInspector(); UpdateCommandStates(); RefreshTimeline();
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
                if (_archive.TryResolveAsset(_project, reference, out var path)) content = new System.Windows.Controls.Image { Source = imageComponent.AssetId!=Guid.Empty ? LoadAssetBitmap(imageComponent.AssetId,path) : LoadBitmapCached(path), Stretch = Stretch.Fill };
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
        if (InteractionPreviewButton.IsChecked==true) return;
        if (sender is not FrameworkElement { Tag: Guid id } || _project.Scene.Objects.FirstOrDefault(x => x.Id == id) is not { } item) return;
        SelectCanvasObject(item); BeginTransform(item, TransformOperation.Move, e.GetPosition(SceneCanvas)); e.Handled = true;
    }
    private void SelectCanvasObject(GameObject item) { _selectedAssetId=null; _selectedId=item.Id; HierarchyList.SelectedItem=item; UpdateSelectionVisuals(); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text=$"Selected: {item.Name}"; }
    private void TransformHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TransformOperation operation } || Selected is not { } item) return; BeginTransform(item, operation, e.GetPosition(SceneCanvas)); e.Handled = true;
    }
    private void BeginTransform(GameObject item, TransformOperation operation, WpfPoint point)
    {
        _dragging = true; _transformEditingStarted=false; _activeTransformOperation = operation; _dragBefore = _sceneEditor.Capture(); _transformPointerStart=new((float)point.X,(float)point.Y); SceneCanvas.CaptureMouse();
    }
    private void SceneCanvas_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return; var point = e.GetPosition(SceneCanvas); var modifiers = TransformModifiers.None; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= TransformModifiers.Alt; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= TransformModifiers.Control;
        ProcessTransformMove(new Vector2((float)point.X, (float)point.Y), modifiers); e.Handled = true;
    }
    private void ProcessTransformMove(Vector2 point, TransformModifiers modifiers)
    {
        if (!_transformEditingStarted)
        {
            if (_dragging && Math.Abs(point.X-_transformPointerStart.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y-_transformPointerStart.Y)<SystemParameters.MinimumVerticalDragDistance) return;
            if (_dragging && Selected is { } item)
            {
                if (PreviewClip(item) is { } clip && clip.Tracks.Any(track=>track.Keyframes.Count>0)) { var displayed=SelectionDisplayedTransform(item); _timelinePlayer.Pause(); item.Transform.Position=displayed.Position; item.Transform.Size=displayed.Size; item.Transform.Scale=displayed.Scale; item.Transform.Rotation=displayed.Rotation; item.Transform.Opacity=displayed.Opacity; SynchronizeAnimationBase(item); ClearAnimationPreview(); }
                _transformTool.Begin(item,_activeTransformOperation,_transformPointerStart);
            }
            else EndAnimationPreviewForEditing();
            _transformEditingStarted=true;
        }
        if (!_profilingEnabled) { _transformTool.Update(point, modifiers); if (Selected is { } editedItem) SynchronizeAnimationBase(editedItem); UpdateSelectedVisual(); RefreshTransformInspector(); return; }
        var allocated = GC.GetAllocatedBytesForCurrentThread(); var total = Stopwatch.GetTimestamp(); var stage = total; _transformTool.Update(point, modifiers); if (Selected is { } profiledItem) SynchronizeAnimationBase(profiledItem); var transform = Stopwatch.GetTimestamp() - stage;
        stage = Stopwatch.GetTimestamp(); UpdateSelectedVisual(); var canvas = Stopwatch.GetTimestamp() - stage; stage = Stopwatch.GetTimestamp(); RefreshTransformInspector(); var inspector = Stopwatch.GetTimestamp() - stage;
        _dragProfiler.Record(Stopwatch.GetTimestamp() - total, transform, canvas, inspector, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
    private void SceneCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return; _dragging = false; SceneCanvas.ReleaseMouseCapture(); _transformTool.End(); var edited=_transformEditingStarted; _transformEditingStarted=false; var changed = edited && _dragBefore is not null && _sceneEditor.CommitExternalChange(_dragBefore); _dragBefore = null;
        if (changed) SetDirty(true); if (edited) { UpdateSelectedVisual(); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); } StatusText.Text=changed ? "Transform updated" : "Object selected"; e.Handled = true;
    }
    private void SceneCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != SceneCanvas || _dragging) return; ClearSelection();
    }
    private void ClearSelection()
    {
        _selectedAssetId = null; _selectedId = null; AssetList.SelectedItem = null; HierarchyList.SelectedItem = null; UpdateSelectionVisuals(); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text = "Selection cleared";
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
        var selectedItem=Selected; UpdateSelectionOverlay(selectedItem,selectedItem is null ? null : SelectionDisplayedTransform(selectedItem));
    }
    private void UpdateSelectedVisual()
    {
        if (Selected is not { } item) return; UpdateObjectVisual(item, EvaluatedTransform.FromBase(item.Transform));
    }
    private void UpdateObjectVisual(GameObject item, EvaluatedTransform t)
    {
        if (!_objectVisuals.TryGetValue(item.Id, out var visual)) return;
        visual.Width = Math.Max(1, t.Size.X); visual.Height = Math.Max(1, t.Size.Y); visual.Opacity = Math.Clamp(t.Opacity, 0, 1); Canvas.SetLeft(visual, t.Position.X); Canvas.SetTop(visual, t.Position.Y);
        if (visual.RenderTransform is TransformGroup group && group.Children.Count == 2) { ((ScaleTransform)group.Children[0]).ScaleX = t.Scale.X; ((ScaleTransform)group.Children[0]).ScaleY = t.Scale.Y; ((RotateTransform)group.Children[1]).Angle = t.Rotation; }
        UpdateSelectionOverlay(item, t);
    }
    private void UpdateSelectionOverlay(GameObject? item, EvaluatedTransform? evaluated = null)
    {
        var visible = item is not null && _objectVisuals.ContainsKey(item.Id); if (_rotationGuide is not null) _rotationGuide.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; foreach (var handle in _transformHandles.Values) handle.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; if (!visible || item is null) return;
        var handleSize = 14 / ViewportActualScale; var handleRadius = handleSize / 2; var stroke = 2 / ViewportActualScale; var rotationDistance = 35 / ViewportActualScale;
        _rotationGuide!.StrokeThickness = stroke; foreach (var handle in _transformHandles.Values) { handle.Width = handleSize; handle.Height = handleSize; handle.StrokeThickness = stroke; }
        var t = evaluated ?? EvaluatedTransform.FromBase(item.Transform); var center = new Vector2(t.Position.X + t.Size.X / 2, t.Position.Y + t.Size.Y / 2);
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
            var info = AssetInspectorInfo.From(asset,_assetManager.UsageCount(_project,asset.Id)); AssetInspectorName.Text = info.Name; AssetInspectorDetails.Text = $"Name\n{info.Name}\n\nType\n{info.Type}\n\nStatus\n{info.Status}\n\nPath\n{info.Path}\n\nExtension\n{info.Extension}\n\nResolution\n{info.Width} × {info.Height}\n\nFormat\n{info.Format}\n\nAlpha\n{(info.HasAlpha ? "Yes" : "No")}\n\nFile Size\n{info.FileSize:N0} bytes\n\nUsed By\n{info.UsageCount} object(s)\n\nAnimated\n{(info.IsAnimated ? "Yes" : "No")}\n\nDuration / Frames / FPS\n{info.Duration?.ToString() ?? "—"} / {info.FrameCount?.ToString() ?? "—"} / {info.FrameRate?.ToString() ?? "—"}\n\nAsset ID\n{info.AssetId}";
            if (_assetManager.TryResolve(_project, asset.Id, out var path)) { AssetInspectorPreview.Source = LoadAssetBitmap(asset.Id,path); MissingAssetInspectorText.Visibility = Visibility.Collapsed; } else { AssetInspectorPreview.Source = null; MissingAssetInspectorText.Visibility = Visibility.Visible; }
        }
        if (item is not null)
        {
            NameBox.Text = item.Name; Xbox.Text = F(item.Transform.Position.X); Ybox.Text = F(item.Transform.Position.Y); ScaleXbox.Text = F(item.Transform.Scale.X); ScaleYbox.Text = F(item.Transform.Scale.Y); WidthBox.Text = F(item.Transform.Size.X); HeightBox.Text = F(item.Transform.Size.Y);
            RotationBox.Text = F(item.Transform.Rotation); OpacityBox.Text = F(item.Transform.Opacity * 100);
            var text = item.GetComponent<TextComponent>(); var clock = item.GetComponent<ClockComponent>(); var date = item.GetComponent<DateComponent>();
            TextInspectorPanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible; ClockInspectorPanel.Visibility = clock is null ? Visibility.Collapsed : Visibility.Visible; DateInspectorPanel.Visibility = date is null ? Visibility.Collapsed : Visibility.Visible;
            TextStyleInspectorPanel.Visibility = text is null && clock is null && date is null ? Visibility.Collapsed : Visibility.Visible;
            if (text is not null) TextContentBox.Text = text.Content;
            if (clock is not null) { var standard=clock.Format is "HH:mm" or "HH:mm:ss" or "hh:mm tt"; ClockFormatBox.Text=standard ? clock.Format : "Custom..."; ClockCustomFormatBox.Text=clock.Format; ClockCustomFormatPanel.Visibility=standard ? Visibility.Collapsed : Visibility.Visible; }
            if (date is not null) { DateFormatBox.Text = date.Format; DateCultureBox.Text = date.Culture; }
            var style = WidgetStyle(item); if (style is not null) { FontFamilyBox.Text = style.FontFamily; FontFamilyBox.ToolTip=IsInstalledFont(style.FontFamily) ? null : $"Font not installed. Preview uses Segoe UI; saved name remains {style.FontFamily}."; FontSizeBox.Text = F(style.FontSize); TextColorBox.Text = ColorText(style.Color); TextAlignmentBox.Text = style.Alignment.ToString(); VerticalAlignmentBox.Text=style.VerticalAlignment.ToString(); BoldBox.IsChecked = style.Bold; ItalicBox.IsChecked = style.Italic; UnderlineBox.IsChecked = style.Underline; }
            RefreshInteractionInspector(item);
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
    private void Inspector_KeyDown(object sender, WpfKeyEventArgs e) { if (e.Key == Key.Enter) { Inspector_Commit(sender, e); _ignoredInspectorCommit=sender as TextBox; Keyboard.ClearFocus(); _ignoredInspectorCommit=null; e.Handled = true; } }
    private void Inspector_Commit(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || ReferenceEquals(sender,_ignoredInspectorCommit) || sender is not TextBox box || Selected is not { } item) return;
        if ((string?)box.Tag == "Name") { if (_sceneEditor.Rename(item.Id, box.Text)) { SetDirty(true); RefreshAll("Object renamed"); } return; }
        if ((string?)box.Tag == "TextContent") { WidgetChanged(_sceneEditor.UpdateComponent<TextComponent>(item.Id, x => x.Content = box.Text), "Text updated"); return; }
        if ((string?)box.Tag == "ClockCustomFormat") { WidgetChanged(_sceneEditor.UpdateComponent<ClockComponent>(item.Id,x=>x.Format=string.IsNullOrWhiteSpace(box.Text) ? "HH:mm" : box.Text),"Clock format updated"); return; }
        if ((string?)box.Tag == "FontFamily") { WidgetChanged(UpdateWidgetStyle(item.Id, font: box.Text), "Font updated"); return; }
        if ((string?)box.Tag == "TextColor") { if (TryColor(box.Text, out var color)) WidgetChanged(UpdateWidgetStyle(item.Id, color: color), "Color updated"); else RefreshInspector(); return; }
        if (!TryParseInspectorFloat(box.Text, out var value)) { RefreshInspector(); return; }
        if (TryCommitSelectedKeyframe(box, item, value)) return;
        if ((string?)box.Tag == "FontSize") { WidgetChanged(UpdateWidgetStyle(item.Id, size: Math.Max(1, value)), "Font size updated"); return; }
        EndAnimationPreviewForEditing(); var source = item.Transform; var changed = new Transform { Position = source.Position, Size = source.Size, Scale = source.Scale, Rotation = source.Rotation, Opacity = source.Opacity };
        switch ((string?)box.Tag)
        {
            case "X": changed.Position = new(value, changed.Position.Y); break; case "Y": changed.Position = new(changed.Position.X, value); break;
            case "ScaleX": changed.Scale = new(value, changed.Scale.Y); break; case "ScaleY": changed.Scale = new(changed.Scale.X, value); break;
            case "Width": changed.Size = new(Math.Max(1, value), changed.Size.Y); break; case "Height": changed.Size = new(changed.Size.X, Math.Max(1, value)); break;
            case "Rotation": changed.Rotation = value; break; case "Opacity": changed.Opacity = Math.Clamp(value / 100, 0, 1); break; default: return;
        }
        if (_sceneEditor.SetTransform(item.Id, changed)) { SetDirty(true); UpdateSelectedVisual(); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text=$"Updated {box.Tag}"; }
    }

    private void WidgetCombo_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item) return;
        bool changed = sender switch
        {
            WpfComboBox box when box == ClockFormatBox && ComboValue(box)=="Custom..." => ShowCustomClockFormat(),
            WpfComboBox box when box == ClockFormatBox => _sceneEditor.UpdateComponent<ClockComponent>(item.Id, x => { x.Format=ComboValue(box); x.Use24Hour=x.Format.StartsWith("HH",StringComparison.Ordinal); x.ShowSeconds=x.Format.Contains(":ss",StringComparison.Ordinal); }),
            WpfComboBox box when box == DateFormatBox => _sceneEditor.UpdateComponent<DateComponent>(item.Id, x => x.Format = ComboValue(box)),
            WpfComboBox box when box == DateCultureBox => _sceneEditor.UpdateComponent<DateComponent>(item.Id, x => x.Culture = ComboValue(box)),
            WpfComboBox box when box == TextAlignmentBox && WidgetFormatter.TryParseAlignment(ComboValue(box), out var alignment) => UpdateWidgetStyle(item.Id, alignment: alignment),
            WpfComboBox box when box == VerticalAlignmentBox && WidgetFormatter.TryParseVerticalAlignment(ComboValue(box),out var vertical) => UpdateWidgetStyle(item.Id,vertical:vertical),
            _ => false
        };
        WidgetChanged(changed, "Widget updated");
    }
    private bool ShowCustomClockFormat() { ClockCustomFormatPanel.Visibility=Visibility.Visible; ClockCustomFormatBox.Focus(); return false; }
    private void TextStyleCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || Selected is not { } item) return;
        WidgetChanged(UpdateWidgetStyle(item.Id, bold: BoldBox.IsChecked == true, italic: ItalicBox.IsChecked == true, underline: UnderlineBox.IsChecked == true), "Text style updated");
    }

    private static string ComboValue(WpfComboBox box) => box.SelectedItem is WpfComboBoxItem item ? item.Content?.ToString() ?? string.Empty : box.Text;

    private void WidgetChanged(bool changed, string status) { if (!changed) return; SetDirty(true); if (_selectedId is Guid id) UpdateWidgetVisual(id); RefreshInspector(); RefreshTimeline(); UpdateCommandStates(); StatusText.Text=status; }
    private bool UpdateWidgetStyle(Guid id, string? font = null, float? size = null, RgbaColor? color = null, MawgliWallpaper.Core.TextAlignment? alignment = null, VerticalTextAlignment? vertical=null, bool? bold = null, bool? italic = null, bool? underline = null)
    {
        void Apply(TextStyle style) { if (font is not null) style.FontFamily = font; if (size is not null) style.FontSize = size.Value; if (color is not null) style.Color = color.Value; if (alignment is not null) style.Alignment = alignment.Value; if (vertical is not null) style.VerticalAlignment=vertical.Value; if (bold is not null) style.Bold = bold.Value; if (italic is not null) style.Italic = italic.Value; if (underline is not null) style.Underline = underline.Value; }
        var target=_project.Scene.Objects.FirstOrDefault(item=>item.Id==id);
        if (target?.GetComponent<TextComponent>() is not null) return _sceneEditor.UpdateComponent<TextComponent>(id, x => Apply(x.Style));
        if (target?.GetComponent<ClockComponent>() is not null) return _sceneEditor.UpdateComponent<ClockComponent>(id, x => Apply(x.Style));
        if (target?.GetComponent<DateComponent>() is not null) return _sceneEditor.UpdateComponent<DateComponent>(id, x => Apply(x.Style));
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
        preview = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap }; ApplyWidgetPreviewStyle(preview,style);
        return true;
    }
    private void UpdateWidgetVisual(Guid id)
    {
        if (!_widgetPreviews.TryGetValue(id,out var preview) || _project.Scene.Objects.FirstOrDefault(item=>item.Id==id) is not { } item || WidgetStyle(item) is not { } style) return;
        if (item.GetComponent<TextComponent>() is { Enabled:true } text) preview.Text=text.Content; else if (item.GetComponent<ClockComponent>() is { Enabled:true } clock) preview.Text=WidgetFormatter.Clock(clock,DateTime.Now); else if (item.GetComponent<DateComponent>() is { Enabled:true } date) preview.Text=WidgetFormatter.Date(date,DateTime.Now); ApplyWidgetPreviewStyle(preview,style); UpdateSelectionVisuals();
    }
    private static void ApplyWidgetPreviewStyle(TextBlock preview,TextStyle style)
    {
        var color=style.Color; preview.FontFamily=new WpfFontFamily(PreviewFontFamily(style.FontFamily)); preview.FontSize=Math.Max(1,style.FontSize); preview.FontWeight=style.Bold ? FontWeights.Bold : FontWeights.Normal; preview.FontStyle=style.Italic ? FontStyles.Italic : FontStyles.Normal; preview.TextDecorations=style.Underline ? System.Windows.TextDecorations.Underline : null; preview.Foreground=new SolidColorBrush(System.Windows.Media.Color.FromArgb(color.A,color.R,color.G,color.B)); preview.TextAlignment=style.Alignment switch { MawgliWallpaper.Core.TextAlignment.Left=>System.Windows.TextAlignment.Left,MawgliWallpaper.Core.TextAlignment.Right=>System.Windows.TextAlignment.Right,_=>System.Windows.TextAlignment.Center }; preview.VerticalAlignment=style.VerticalAlignment switch { VerticalTextAlignment.Top=>System.Windows.VerticalAlignment.Top,VerticalTextAlignment.Bottom=>System.Windows.VerticalAlignment.Bottom,_=>System.Windows.VerticalAlignment.Center };
    }
    private static bool IsInstalledFont(string? name) => !string.IsNullOrWhiteSpace(name) && Fonts.SystemFontFamilies.Any(font=>font.Source.Equals(name,StringComparison.OrdinalIgnoreCase));
    private static string PreviewFontFamily(string? name) => IsInstalledFont(name) ? name! : "Segoe UI";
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
            else if (e.Key == Key.C && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase && _keyframeSelection.Ids.Count>0) { TimelineCopyKeyframe_Click(sender,e); e.Handled=true; }
            else if (e.Key == Key.V && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase && _keyframeClipboard is not null) { TimelinePasteKeyframe_Click(sender,e); e.Handled=true; }
            else if (e.Key == Key.D && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase) { if (_keyframeSelection.Ids.Count>0) TimelineDuplicateKeyframe_Click(sender,e); else Duplicate_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.N) { New_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.O) { Load_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { SaveProjectAs(); e.Handled = true; }
            else if (e.Key == Key.S) { SaveProject(); e.Handled = true; }
        }
        else if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox)) { if (_keyframeSelection.Ids.Count>0) TimelineDeleteKeyframe_Click(sender,e); else Delete_Click(sender, e); e.Handled = true; }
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
    private void CompositionTarget_Rendering(object? sender, EventArgs e) { if (_profilingEnabled) _dragProfiler.FrameRendered(); UpdateTimelinePlayback(); }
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
            results.Add(RunStage5AAssetFoundationSmoke(tempImage));
            results.Add(RunStage5InteractionSmoke(tempImage));
            results.Add(await RunStage3DWidgetSmoke());
            results.Add(RunGlobalTimelinePreviewSmoke());
            results.Add(RunInspectorKeyframeCommitTrace());
            results.Add(RunStage4B2EditingSmoke(tempImage));
            results.Add(RunAnimatedDragRootCauseTrace(tempImage));
            results.Add(RunAnimatedSelectionRootCauseTrace(tempImage));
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
            _project=_archive.CreateProject("Manual Transform sync regression"); _sceneEditor=new(_project.Scene); var syncItem=_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Sync",new(256,256)); syncItem.Transform.Position=new(100,100); _selectedId=syncItem.Id; RefreshAll(); EnsureTimelineEditor(); var syncClip=_timelineEditor!.CreateClip(syncItem.Id,"Sync",2)!; _timelineEditor.AddOrUpdateTransformKeyframe(syncItem.Id,syncClip.Id,AnimationProperty.Position,0,syncItem); syncItem.Transform.Position=new(600,500); _timelineEditor.AddOrUpdateTransformKeyframe(syncItem.Id,syncClip.Id,AnimationProperty.Position,2,syncItem); _timelinePlayer.SetClip(syncClip); _timelinePlayer.Seek(1); ApplyTimelinePreview(); EndAnimationPreviewForEditing(); var syncTransform=new Transform { Position=new(300,400),Size=syncItem.Transform.Size,Scale=new(2,.5f),Rotation=45,Opacity=.5f }; _dragProfiler.Reset(); if (!_sceneEditor.SetTransform(syncItem.Id,syncTransform)) throw new InvalidOperationException("Manual Transform after Preview was not recorded."); UpdateSelectedVisual(); RefreshInspector(); var syncVisual=_objectVisuals[syncItem.Id]; var syncGroup=(TransformGroup)syncVisual.RenderTransform; if (Math.Abs(Canvas.GetLeft(syncVisual)-300)>.01 || Math.Abs(Canvas.GetTop(syncVisual)-400)>.01 || Math.Abs(((ScaleTransform)syncGroup.Children[0]).ScaleX-2)>.01 || Math.Abs(((ScaleTransform)syncGroup.Children[0]).ScaleY-.5)>.01 || Math.Abs(((RotateTransform)syncGroup.Children[1]).Angle-45)>.01 || Math.Abs(syncVisual.Opacity-.5)>.01) throw new InvalidOperationException("Manual Transform did not update the existing visual immediately."); var syncMetrics=_dragProfiler.Snapshot(); if (syncMetrics.CanvasRebuilds!=0 || syncMetrics.VisualsCreated!=0 || syncMetrics.BitmapLoads!=0) throw new InvalidOperationException("Manual Transform synchronization rebuilt Scene visuals."); foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(syncItem.Id,syncClip.Id,property,1,syncItem); var synced=AnimationEvaluator.EvaluateTransform(syncClip,1,syncItem,AnimationBaseTransform(syncItem)); if (synced.Position!=new Vector2(300,400) || synced.Scale!=new Vector2(2,.5f) || Math.Abs(synced.Rotation-45)>.01 || Math.Abs(synced.Opacity-.5)>.01) throw new InvalidOperationException("New Keyframe did not capture current Editor/Base state."); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="ManualTransformAfterPreview",Mode="Position + Scale + Rotation + Opacity",Metrics=syncMetrics });
            if (Math.Abs(_timelinePlayer.CurrentTime-1)>.00001) throw new InvalidOperationException("Manual Transform changed Timeline CurrentTime."); _timelinePlayer.Seek(1.5); ApplyTimelinePreview(); if (Math.Abs(_timelinePlayer.CurrentTime-1.5)>.00001 || Math.Abs(Canvas.GetLeft(syncVisual)-450)>.01 || Math.Abs(Canvas.GetTop(syncVisual)-450)>.01) throw new InvalidOperationException("Timeline seek after Manual Transform did not evaluate at CurrentTime."); _timelinePlayer.Seek(2); ApplyTimelinePreview(); if (Math.Abs(Canvas.GetLeft(syncVisual)-600)>.01 || Math.Abs(Canvas.GetTop(syncVisual)-500)>.01) throw new InvalidOperationException("Playhead did not return to Key 2 at 2 seconds.");
            _project=_archive.CreateProject("Exact Timeline seek regression"); _sceneEditor=new(_project.Scene); var seekItem=_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Seek",new(256,256)); seekItem.Transform.Position=new(0,0); seekItem.Transform.Scale=new(1,1); seekItem.Transform.Rotation=0; seekItem.Transform.Opacity=1; _selectedId=seekItem.Id; RefreshAll(); EnsureTimelineEditor(); var seekClip=_timelineEditor!.CreateClip(seekItem.Id,"Seek",3)!; foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(seekItem.Id,seekClip.Id,property,0,seekItem); seekItem.Transform.Position=new(300,300); _timelineEditor.AddOrUpdateTransformKeyframe(seekItem.Id,seekClip.Id,AnimationProperty.Position,3,seekItem); seekItem.Transform.Scale=new(2,2); _timelineEditor.AddOrUpdateTransformKeyframe(seekItem.Id,seekClip.Id,AnimationProperty.Scale,3,seekItem); seekItem.Transform.Rotation=90; _timelineEditor.AddOrUpdateTransformKeyframe(seekItem.Id,seekClip.Id,AnimationProperty.Rotation,3,seekItem); seekItem.Transform.Opacity=0; _timelineEditor.AddOrUpdateTransformKeyframe(seekItem.Id,seekClip.Id,AnimationProperty.Opacity,3,seekItem); RefreshTimeline(); _timelinePlayer.SetClip(seekClip); var retainedKey=seekClip.Tracks.First().Keyframes.Last().Id; _keyframeSelection.Click(retainedKey,false); _dragProfiler.Reset(); foreach (var time in new[] { 0d,.5,1,1.5,2,2.5,3 }) { SeekTo(time); var expected=(float)(time/3); var state=AnimationEvaluator.EvaluateTransform(seekClip,time,seekItem,AnimationBaseTransform(seekItem)); var visual=_objectVisuals[seekItem.Id]; var group=(TransformGroup)visual.RenderTransform; if (Math.Abs(_timelinePlayer.CurrentTime-time)>.00001 || Math.Abs(Canvas.GetLeft(visual)-state.Position.X)>.01 || Math.Abs(Canvas.GetTop(visual)-state.Position.Y)>.01 || Math.Abs(((ScaleTransform)group.Children[0]).ScaleX-state.Scale.X)>.01 || Math.Abs(((RotateTransform)group.Children[1]).Angle-state.Rotation)>.01 || Math.Abs(visual.Opacity-state.Opacity)>.01 || Math.Abs(state.Position.X-300*expected)>.01) throw new InvalidOperationException($"Exact Timeline seek failed at {time}s."); } if (!_keyframeSelection.Contains(retainedKey)) throw new InvalidOperationException("Timeline seek changed Keyframe selection."); var seekMetrics=_dragProfiler.Snapshot(); if (seekMetrics.CanvasRebuilds!=0 || seekMetrics.VisualsCreated!=0 || seekMetrics.BitmapLoads!=0) throw new InvalidOperationException("Timeline seek rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="ExactTimelineSeek",Mode="0, .5, 1, 1.5, 2, 2.5, 3",Metrics=seekMetrics });
            TimelinePanel.Visibility=Visibility.Visible; TimelineRow.Height=new GridLength(230); RefreshTimeline(); TimelineContent.UpdateLayout(); TimelineRulerCanvas.UpdateLayout(); var seekCanvas=_trackCanvases[AnimationProperty.Position]; seekCanvas.UpdateLayout(); var rulerWidth=Math.Max(1,TimelineRulerCanvas.ActualWidth); var trackWidth=Math.Max(1,seekCanvas.ActualWidth); var seekSceneBefore=JsonSerializer.Serialize(_project.Scene); var seekKeysBefore=JsonSerializer.Serialize(seekClip.Tracks.SelectMany(track=>track.Keyframes)); var seekDuration=seekClip.Duration; var seekSelectedObject=_selectedId; foreach (var time in new[] { 0d,.5,1,1.5,2,2.5,3 }) AssertTimelineSeekVisual(seekItem,seekClip,XToTime(TimeToX(time,3,rulerWidth),3,rulerWidth)); foreach (var time in new[] { 3d,2.5,2,1.5,1,.5,0 }) AssertTimelineSeekVisual(seekItem,seekClip,XToTime(TimeToX(time,3,trackWidth),3,trackWidth)); AssertTimelineSeekVisual(seekItem,seekClip,XToTime(-20,3,trackWidth)); if (Math.Abs(_timelinePlayer.CurrentTime)>.00001) throw new InvalidOperationException("Seek before first key was not clamped to zero."); AssertTimelineSeekVisual(seekItem,seekClip,XToTime(trackWidth+20,3,trackWidth)); if (Math.Abs(_timelinePlayer.CurrentTime-3)>.00001) throw new InvalidOperationException("Seek after last key was not clamped to Duration."); if (JsonSerializer.Serialize(_project.Scene)!=seekSceneBefore || JsonSerializer.Serialize(seekClip.Tracks.SelectMany(track=>track.Keyframes))!=seekKeysBefore || seekClip.Duration!=seekDuration || _selectedId!=seekSelectedObject || !_keyframeSelection.Contains(retainedKey)) throw new InvalidOperationException("Timeline seek mutated Scene, keys, duration, object selection, or key selection."); var fullSeekMetrics=_dragProfiler.Snapshot(); if (fullSeekMetrics.CanvasRebuilds!=0 || fullSeekMetrics.VisualsCreated!=0 || fullSeekMetrics.BitmapLoads!=0) throw new InvalidOperationException("Ruler/track Timeline seek rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="RulerAndTrackSeek",Mode="Forward + reverse + clamp",Metrics=fullSeekMetrics });
            var emptyClip=_timelineEditor.CreateClip(seekItem.Id,"Empty Seek",3)!; _timelinePlayer.SetClip(emptyClip); RefreshTimeline(); var emptySceneBefore=JsonSerializer.Serialize(_project.Scene); _dragProfiler.Reset(); AssertTimelineSeekVisual(seekItem,emptyClip,1.5); if (JsonSerializer.Serialize(_project.Scene)!=emptySceneBefore || emptyClip.Tracks.Count!=0) throw new InvalidOperationException("Seek with no keys mutated Scene data."); var emptySeekMetrics=_dragProfiler.Snapshot(); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="EmptyTimelineSeek",Mode="Base state",Metrics=emptySeekMetrics });
            var oneClip=_timelineEditor.CreateClip(seekItem.Id,"One Key Seek",3)!; _timelineEditor.AddOrUpdateKeyframe(seekItem.Id,oneClip.Id,AnimationProperty.PositionX,1,123); _timelinePlayer.SetClip(oneClip); RefreshTimeline(); var oneSceneBefore=JsonSerializer.Serialize(_project.Scene); _dragProfiler.Reset(); AssertTimelineSeekVisual(seekItem,oneClip,0); if (Math.Abs(Canvas.GetLeft(_objectVisuals[seekItem.Id])-123)>.01) throw new InvalidOperationException("Seek before a single key did not use its value."); AssertTimelineSeekVisual(seekItem,oneClip,3); if (Math.Abs(Canvas.GetLeft(_objectVisuals[seekItem.Id])-123)>.01 || JsonSerializer.Serialize(_project.Scene)!=oneSceneBefore || oneClip.Tracks.Single().Keyframes.Count!=1) throw new InvalidOperationException("Seek with one key mutated or ignored its value."); var oneSeekMetrics=_dragProfiler.Snapshot(); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="SingleKeyTimelineSeek",Mode="Before + after key",Metrics=oneSeekMetrics });
            _timelineEditor.SelectClip(seekItem.Id,seekClip.Id); RefreshTimeline(); _timelinePlayer.SetClip(seekClip); seekCanvas=_trackCanvases[AnimationProperty.Position]; seekCanvas.UpdateLayout(); TimelineRulerCanvas.UpdateLayout(); var trackOriginOnRuler=seekCanvas.TranslatePoint(new WpfPoint(0,0),TimelineRulerCanvas).X; foreach (var time in new[] { 0d,.5,1,1.5,2,2.5,3 }) { var rulerX=TimeToX(time,seekClip.Duration,TimelineRulerCanvas.ActualWidth); var trackLocalX=rulerX-trackOriginOnRuler; var mapped=TimeFromSurfacePoint(seekCanvas,new WpfPoint(trackLocalX,0),seekClip); if (Math.Abs(mapped-time)>.00001) throw new InvalidOperationException($"Track/ruler coordinate trace mismatch at {time}s: origin={trackOriginOnRuler}, mapped={mapped}."); SeekTo(mapped); AssertTimelineSeekVisual(seekItem,seekClip,time); } var stopSceneBefore=JsonSerializer.Serialize(_project.Scene); var stopKeysBefore=JsonSerializer.Serialize(seekClip); var stopSelectedObject=_selectedId; var stopSelectedKeys=_keyframeSelection.Ids.ToHashSet(); _dragProfiler.Reset(); SeekTo(3); StopTimelinePreview(); AssertTimelineSeekVisual(seekItem,seekClip,0); if (Math.Abs(_timelinePlayer.CurrentTime)>.00001 || Math.Abs(Canvas.GetLeft(_objectVisuals[seekItem.Id]))>.01 || JsonSerializer.Serialize(_project.Scene)!=stopSceneBefore || JsonSerializer.Serialize(seekClip)!=stopKeysBefore || _selectedId!=stopSelectedObject || !_keyframeSelection.Ids.SetEquals(stopSelectedKeys)) throw new InvalidOperationException("Stop did not evaluate clip start or mutated editor state."); SeekTo(1.5); _timelinePlayer.Play(); _timelinePlayer.Update(.25); ApplyTimelinePreview(); StopTimelinePreview(); AssertTimelineSeekVisual(seekItem,seekClip,0); SeekTo(2); StopTimelinePreview(); AssertTimelineSeekVisual(seekItem,seekClip,0); SeekTo(2); _timelinePlayer.Play(); StopTimelinePreview(); AssertTimelineSeekVisual(seekItem,seekClip,0); var stopMetrics=_dragProfiler.Snapshot(); if (stopMetrics.CanvasRebuilds!=0 || stopMetrics.VisualsCreated!=0 || stopMetrics.BitmapLoads!=0) throw new InvalidOperationException("Stop rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="TimelineCoordinateTraceAndStop",Mode="Track→Ruler→Time + Stop→Evaluate(0)",Metrics=stopMetrics });
            foreach (var selectionKind in new[] { "Image","Text","Clock","Date" }) { _project=_archive.CreateProject($"Animated selection {selectionKind}"); _sceneEditor=new(_project.Scene); var selectionItem=selectionKind switch { "Image"=>_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Animated Image",new(256,256)),"Text"=>_sceneEditor.AddText(),"Clock"=>_sceneEditor.AddClock(),_=>_sceneEditor.AddDate() }; selectionItem.Transform.Position=new(100,100); selectionItem.Transform.Scale=new(1,1); selectionItem.Transform.Rotation=0; selectionItem.Transform.Opacity=1; _selectedId=selectionItem.Id; RefreshAll(); EnsureTimelineEditor(); var selectionClip=_timelineEditor!.CreateClip(selectionItem.Id,"Selection",3)!; foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(selectionItem.Id,selectionClip.Id,property,0,selectionItem); selectionItem.Transform.Position=new(800,500); _timelineEditor.AddOrUpdateTransformKeyframe(selectionItem.Id,selectionClip.Id,AnimationProperty.Position,3,selectionItem); selectionItem.Transform.Scale=new(2,.5f); _timelineEditor.AddOrUpdateTransformKeyframe(selectionItem.Id,selectionClip.Id,AnimationProperty.Scale,3,selectionItem); selectionItem.Transform.Rotation=90; _timelineEditor.AddOrUpdateTransformKeyframe(selectionItem.Id,selectionClip.Id,AnimationProperty.Rotation,3,selectionItem); selectionItem.Transform.Opacity=.2f; _timelineEditor.AddOrUpdateTransformKeyframe(selectionItem.Id,selectionClip.Id,AnimationProperty.Opacity,3,selectionItem); TimelinePanel.Visibility=Visibility.Visible; TimelineRow.Height=new GridLength(230); RefreshTimeline(); _keyframeSelection.Clear(); _keyframeSelection.Click(selectionClip.Tracks.First().Keyframes.Last().Id,false); _dragProfiler.Reset(); foreach (var selectionTime in new[] { 0d,.5,1.5,2.5,3 }) AssertCanvasSelectionPreservesPreview(selectionItem,selectionClip,selectionTime); var selectionMetrics=_dragProfiler.Snapshot(); if (selectionMetrics.CanvasRebuilds!=0 || selectionMetrics.VisualsCreated!=0 || selectionMetrics.BitmapLoads!=0) throw new InvalidOperationException($"Animated {selectionKind} selection rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind=selectionKind,ObjectCount=1,Operation="AnimatedObjectSelection",Mode="0, .5, 1.5, 2.5, 3",Metrics=selectionMetrics }); }
            _project = _archive.CreateProject("Timeline preview regression"); _sceneEditor = new(_project.Scene); var animated = _sceneEditor.AddImage(_archive.ImportAsset(_project, tempImage), "Animated", new(256,256)); _selectedId = animated.Id; RefreshAll(); EnsureTimelineEditor();
            animated.Transform.Position=new(100,100); animated.Transform.Scale=new(1,1); animated.Transform.Rotation=0; animated.Transform.Opacity=1; var previewClip = _timelineEditor!.CreateClip(animated.Id, "Preview", 2)!; _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Position,0,animated); _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Scale,0,animated); _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Rotation,0,animated); _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Opacity,0,animated); animated.Transform.Position=new(600,500); _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Position,2,animated); animated.Transform.Scale=new(2,.5f); _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Scale,2,animated); animated.Transform.Rotation=90; _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Rotation,2,animated); animated.Transform.Opacity=.2f; _timelineEditor.AddOrUpdateTransformKeyframe(animated.Id,previewClip.Id,AnimationProperty.Opacity,2,animated); _timelinePlayer.SetClip(previewClip);
            foreach (var sample in new[] { (Time:0d,X:100d,Y:100d,Sx:1d,Sy:1d,Rotation:0d,Opacity:1d),(Time:.5,X:225d,Y:200d,Sx:1.25,Sy:.875,Rotation:22.5,Opacity:.8),(Time:1d,X:350d,Y:300d,Sx:1.5,Sy:.75,Rotation:45d,Opacity:.6),(Time:1.5,X:475d,Y:400d,Sx:1.75,Sy:.625,Rotation:67.5,Opacity:.4),(Time:2d,X:600d,Y:500d,Sx:2d,Sy:.5,Rotation:90d,Opacity:.2) }) { _timelinePlayer.Seek(sample.Time); ApplyTimelinePreview(); var visual=_objectVisuals[animated.Id]; var group=(TransformGroup)visual.RenderTransform; var scale=(ScaleTransform)group.Children[0]; var rotation=(RotateTransform)group.Children[1]; if (Math.Abs(Canvas.GetLeft(visual)-sample.X)>.01 || Math.Abs(Canvas.GetTop(visual)-sample.Y)>.01 || Math.Abs(scale.ScaleX-sample.Sx)>.01 || Math.Abs(scale.ScaleY-sample.Sy)>.01 || Math.Abs(rotation.Angle-sample.Rotation)>.01 || Math.Abs(visual.Opacity-sample.Opacity)>.01) throw new InvalidOperationException($"Combined Timeline visual evaluation failed at {sample.Time}s."); }
            foreach (var key in new[] { (.5,22.5),(1d,45d),(1.5,67.5) }) _timelineEditor.AddOrUpdateKeyframe(animated.Id,previewClip.Id,AnimationProperty.Rotation,key.Item1,key.Item2); TimelinePanel.Visibility=Visibility.Visible; TimelineRow.Height=new GridLength(230); RefreshTimeline(); TimelineContent.UpdateLayout(); var rotationKeys=previewClip.Tracks.First(track=>track.Property==AnimationProperty.Rotation).Keyframes; _keyframeSelection.Clear(); foreach (var key in rotationKeys.Where(key=>key.Time is .5 or 1 or 1.5)) _keyframeSelection.Click(key.Id,true); RefreshTimeline(); var selectedMarkers=_trackCanvases.Values.SelectMany(canvas=>canvas.Children.OfType<System.Windows.Controls.Button>()).Count(button=>button.Tag is TimelineKeyTag tag && _keyframeSelection.Contains(tag.Id)); if (selectedMarkers!=3) throw new InvalidOperationException($"Timeline Ctrl multi-selection expected 3 markers, got {selectedMarkers}.");
            _dragProfiler.Reset(); PositionSelectedKeyPreviews(previewClip,.1); var keyDragMetrics=_dragProfiler.Snapshot(); if (keyDragMetrics.CanvasRebuilds!=0 || keyDragMetrics.VisualsCreated!=0 || keyDragMetrics.BitmapLoads!=0) throw new InvalidOperationException("Multi-keyframe drag rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind="Timeline",ObjectCount=1,Operation="MultiKeyDrag",Mode="3 keys",Metrics=keyDragMetrics }); var selectedIds=_keyframeSelection.Ids.ToArray(); _timelineEditor.MoveKeyframes(animated.Id,previewClip.Id,selectedIds,.1); var movedTimes=previewClip.Tracks.First(track=>track.Property==AnimationProperty.Rotation).Keyframes.Where(key=>selectedIds.Contains(key.Id)).Select(key=>key.Time).ToArray(); if (!movedTimes.Zip(new[] {.6,1.1,1.6}).All(pair=>Math.Abs(pair.First-pair.Second)<.00001)) throw new InvalidOperationException("Timeline group move did not preserve intervals."); _timelineEditor.DeleteKeyframes(animated.Id,previewClip.Id,selectedIds); if (_sceneEditor.Undo()==false) throw new InvalidOperationException("Timeline group delete Undo failed.");
            _dragProfiler.Reset(); for (var frame=0; frame<120; frame++) { _timelinePlayer.Seek(frame/119d*2); ApplyTimelinePreview(); await Dispatcher.Yield(DispatcherPriority.Render); }
            var timelineMetrics=_dragProfiler.Snapshot(); if (timelineMetrics.CanvasRebuilds!=0 || timelineMetrics.VisualsCreated!=0 || timelineMetrics.BitmapLoads!=0) throw new InvalidOperationException($"Timeline preview regression: rebuilds={timelineMetrics.CanvasRebuilds}, visuals={timelineMetrics.VisualsCreated}, bitmaps={timelineMetrics.BitmapLoads}.");
            results.Add(new { Zoom=100, Kind="Image", ObjectCount=1, Operation="TimelinePreview", Mode="120 frames", Metrics=timelineMetrics });
            var diagnosticBase=AnimationBaseTransform(_project.Scene.Objects.Single(item=>item.Id==animated.Id)); if (diagnosticBase.Position!=new Vector2(100,100) || diagnosticBase.Scale!=new Vector2(1,1) || Math.Abs(diagnosticBase.Rotation)>.01 || Math.Abs(diagnosticBase.Opacity-1)>.01) throw new InvalidOperationException($"Captured Animation base is invalid: position={diagnosticBase.Position}, scale={diagnosticBase.Scale}, rotation={diagnosticBase.Rotation}, opacity={diagnosticBase.Opacity}.");
            previewClip=_project.Scene.Objects.Single(item=>item.Id==animated.Id).GetComponent<AnimationComponent>()!.Clips.Single(clip=>clip.Id==previewClip.Id);
            _timelinePlayer.Seek(1); ApplyTimelinePreview(); var allPreviewKeys=previewClip.Tracks.SelectMany(track=>track.Keyframes).Select(key=>key.Id).ToArray(); _dragProfiler.Reset(); if (!_timelineEditor.DeleteKeyframes(animated.Id,previewClip.Id,allPreviewKeys)) throw new InvalidOperationException("Delete-all Timeline keys failed."); ApplyTimelinePreview(); var clearedVisual=_objectVisuals[animated.Id]; var clearedGroup=(TransformGroup)clearedVisual.RenderTransform; var clearedScale=(ScaleTransform)clearedGroup.Children[0]; var clearedRotation=(RotateTransform)clearedGroup.Children[1]; if (Math.Abs(Canvas.GetLeft(clearedVisual)-100)>.01 || Math.Abs(Canvas.GetTop(clearedVisual)-100)>.01 || Math.Abs(clearedScale.ScaleX-1)>.01 || Math.Abs(clearedScale.ScaleY-1)>.01 || Math.Abs(clearedRotation.Angle)>.01 || Math.Abs(clearedVisual.Opacity-1)>.01) throw new InvalidOperationException("Delete-all did not restore the Animation base state."); var clearMetrics=_dragProfiler.Snapshot(); if (clearMetrics.CanvasRebuilds!=0 || clearMetrics.VisualsCreated!=0 || clearMetrics.BitmapLoads!=0) throw new InvalidOperationException("Clearing Animation preview rebuilt Scene visuals."); if (!_sceneEditor.Undo()) throw new InvalidOperationException("Delete-all Undo failed."); RefreshTimeline(); _timelinePlayer.Seek(1); ApplyTimelinePreview(); if (Math.Abs(Canvas.GetLeft(clearedVisual)-350)>.01) throw new InvalidOperationException("Delete-all Undo did not restore fresh preview evaluation."); if (!_sceneEditor.Redo()) throw new InvalidOperationException("Delete-all Redo failed."); RefreshTimeline(); ApplyTimelinePreview(); if (Math.Abs(Canvas.GetLeft(clearedVisual)-100)>.01) throw new InvalidOperationException("Delete-all Redo did not clear preview state."); results.Add(new { Zoom=100,Kind="Image",ObjectCount=1,Operation="ClearAnimationPreview",Mode="Delete all + Undo/Redo",Metrics=clearMetrics });
            _project=_archive.CreateProject("Timeline 100 key regression"); _sceneEditor=new(_project.Scene); var manyKeysObject=_sceneEditor.AddText(); _selectedId=manyKeysObject.Id; RefreshAll(); EnsureTimelineEditor(); var manyKeysClip=_timelineEditor!.CreateClip(manyKeysObject.Id,"100 Keys",10)!; for (var index=0;index<100;index++) { manyKeysObject.Transform.Position=new(index,index*2); _timelineEditor.AddOrUpdateTransformKeyframe(manyKeysObject.Id,manyKeysClip.Id,AnimationProperty.Position,index/10d,manyKeysObject); } TimelinePanel.Visibility=Visibility.Visible; TimelineRow.Height=new GridLength(230); _dragProfiler.Reset(); RefreshTimeline(); TimelineContent.UpdateLayout(); await Dispatcher.Yield(DispatcherPriority.Render); var markerCount=_trackCanvases.Values.SelectMany(canvas=>canvas.Children.OfType<System.Windows.Controls.Button>()).Count(); if (markerCount!=100) throw new InvalidOperationException($"Timeline expected 100 compound Position markers, got {markerCount}."); var manyKeyMetrics=_dragProfiler.Snapshot(); if (manyKeyMetrics.CanvasRebuilds!=0 || manyKeyMetrics.VisualsCreated!=0 || manyKeyMetrics.BitmapLoads!=0) throw new InvalidOperationException("100-key Timeline UI rebuilt Scene visuals."); results.Add(new { Zoom=100,Kind="Timeline",ObjectCount=1,Operation="Create100Keyframes",Mode="Compound Position",Metrics=manyKeyMetrics });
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
        catch (Exception error) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!); File.WriteAllText(outputPath, JsonSerializer.Serialize(new { Error=error.ToString() },new JsonSerializerOptions { WriteIndented=true })); }
        finally { if (File.Exists(tempImage)) File.Delete(tempImage); _dirty = false; Close(); }
    }
    private object RunStage5AAssetFoundationSmoke(string sourceImage)
    {
        _project=_archive.CreateProject("Stage 5A asset smoke"); _sceneEditor=new(_project.Scene); ClearBitmapCaches(); var history=new AssetHistoryService(_sceneEditor,_assetManager,_project); var asset=history.ImportImage(sourceImage) ?? throw new InvalidOperationException("Stage 5A import failed.");
        var sharedId=asset.Id; var first=AssetSceneDropService.CreateImage(_sceneEditor,asset,new(0,0)); var second=AssetSceneDropService.CreateImage(_sceneEditor,asset,new(20,20)); for (var index=2;index<50;index++) { var item=_sceneEditor.AddImage(sharedId,$"Shared {index+1}",new(64,64)); item.Transform.Position=new(index*3,index*2); } var secondBefore=second.Transform.Position; first.Transform.Position=new(123,234); if (second.Transform.Position!=secondBefore) throw new InvalidOperationException("Stage 5A instance transforms are not independent."); _selectedId=first.Id; _dragProfiler.Reset(); RefreshAll(); var loadMetrics=_dragProfiler.Snapshot();
        if (loadMetrics.BitmapLoads!=1 || _assetBitmapCache.DiskLoads!=1 || _project.Scene.Objects.Any(item=>item.GetComponent<ImageComponent>()?.AssetId!=sharedId)) throw new InvalidOperationException($"Stage 5A shared cache failed: bitmap loads={loadMetrics.BitmapLoads}, asset cache loads={_assetBitmapCache.DiskLoads}.");
        var replacement=Path.Combine(Path.GetTempPath(),$"mawgli-stage5a-replace-{Guid.NewGuid():N}.bmp"); using (var bitmap=new System.Drawing.Bitmap(32,48)) bitmap.Save(replacement); var archivePath=Path.Combine(Path.GetTempPath(),$"mawgli-stage5a-{Guid.NewGuid():N}.mwp"); var relocated=Path.Combine(Path.GetTempPath(),$"mawgli-stage5a-moved-{Guid.NewGuid():N}.mwp");
        try
        {
            var objectIds=_project.Scene.Objects.Select(item=>item.Id).ToArray(); if (!history.Replace(sharedId,replacement)) throw new InvalidOperationException("Stage 5A replace failed."); if (_project.Assets.Single().Id!=sharedId || !_project.Scene.Objects.Select(item=>item.Id).SequenceEqual(objectIds)) throw new InvalidOperationException("Stage 5A replace changed stable IDs."); if (!_sceneEditor.Undo() || _project.Assets.Single().Id!=sharedId || !_sceneEditor.Redo()) throw new InvalidOperationException("Stage 5A replace Undo/Redo failed.");
            if (!history.Delete(sharedId) || _project.Assets.Count!=0 || _project.Scene.Objects.Count!=50) throw new InvalidOperationException("Stage 5A safe delete changed Scene objects."); RefreshCanvas(); if (!_sceneEditor.Undo() || _project.Assets.Single().Id!=sharedId) throw new InvalidOperationException("Stage 5A delete Undo failed.");
            _archive.Save(_project,archivePath); File.Copy(archivePath,relocated,true); using var loaded=_archive.Load(relocated); var loadedAsset=loaded.Project.Assets.Single(); if (loadedAsset.Id!=sharedId || loadedAsset.ImportStatus!=AssetImportStatus.Imported || loaded.Project.Scene.Objects.Count!=50 || loaded.Project.Scene.Objects.Any(item=>item.GetComponent<ImageComponent>()?.AssetId!=sharedId) || !_archive.TryResolveAsset(loaded.Project,sharedId,out _)) throw new InvalidOperationException("Stage 5A relocated project round-trip failed.");
            var missing=ProjectArchive.CloneAsset(loadedAsset); _assetManager.Delete(loaded.Project,sharedId); _assetManager.Restore(loaded.Project,missing,null); if (_assetManager.TryResolve(loaded.Project,sharedId,out _)) throw new InvalidOperationException("Stage 5A missing-asset state unexpectedly resolved."); missing.ImportStatus=AssetImportStatus.Missing;
        }
        finally { if (File.Exists(replacement)) File.Delete(replacement); if (File.Exists(archivePath)) File.Delete(archivePath); if (File.Exists(relocated)) File.Delete(relocated); }
        return new { Zoom=100,Kind="Image Asset",ObjectCount=50,Operation="Stage5AAssetFoundation",Mode="Import + shared cache + Replace + Delete + Undo/Redo + Save/Load + relocation + missing",Metrics=loadMetrics };
    }
    private async Task<object> RunStage3DWidgetSmoke()
    {
        _project=_archive.CreateProject("Stage 3D widget smoke"); _sceneEditor=new(_project.Scene); var text=_sceneEditor.AddText(); var clock=_sceneEditor.AddClock(); var date=_sceneEditor.AddDate(); _selectedId=text.Id; RefreshAll(); if (ClockFormatBox.Items.OfType<WpfComboBoxItem>().Select(item=>item.Content?.ToString()).Where(value=>value is not null).Cast<string>().ToArray() is not ["HH:mm","HH:mm:ss","hh:mm tt","Custom..."]) throw new InvalidOperationException("Stage 3D Clock Format dropdown options are invalid."); var textVisual=_widgetPreviews[text.Id]; _dragProfiler.Reset();
        TextContentBox.Text="Stage 3D\nText"; Inspector_Commit(TextContentBox,new RoutedEventArgs()); FontFamilyBox.Text="Definitely Missing Mawgli Font"; Inspector_Commit(FontFamilyBox,new RoutedEventArgs()); FontSizeBox.Text="41"; Inspector_Commit(FontSizeBox,new RoutedEventArgs()); TextColorBox.Text="#80402010"; Inspector_Commit(TextColorBox,new RoutedEventArgs());
        WidgetChanged(UpdateWidgetStyle(text.Id,bold:true,italic:true,underline:true,alignment:MawgliWallpaper.Core.TextAlignment.Right,vertical:VerticalTextAlignment.Bottom),"Text polished");
        var textComponent=text.GetComponent<TextComponent>()!; if (textComponent.Content!="Stage 3D\nText" || textComponent.FontFamily!="Definitely Missing Mawgli Font" || textComponent.FontSize!=41 || textComponent.Color!=new RgbaColor(0x40,0x20,0x10,0x80) || !textComponent.Style.Bold || !textComponent.Style.Italic || !textComponent.Style.Underline || textComponent.Alignment!=MawgliWallpaper.Core.TextAlignment.Right || textComponent.VerticalAlignment!=VerticalTextAlignment.Bottom || !ReferenceEquals(textVisual,_widgetPreviews[text.Id]) || textVisual.FontFamily.Source!="Segoe UI" || textVisual.TextAlignment!=System.Windows.TextAlignment.Right || textVisual.VerticalAlignment!=System.Windows.VerticalAlignment.Bottom) throw new InvalidOperationException("Stage 3D Text Inspector/style/fallback/alignment smoke failed.");
        var beforeResize=text.Transform.Position; var resized=new Transform { Position=text.Transform.Position,Size=new(620,180),Scale=text.Transform.Scale,Rotation=27,Opacity=.65f }; if (!_sceneEditor.SetTransform(text.Id,resized)) throw new InvalidOperationException("Stage 3D Text transform smoke failed."); UpdateSelectedVisual(); if (text.Transform.Position!=beforeResize || textComponent.Alignment!=MawgliWallpaper.Core.TextAlignment.Right || textComponent.VerticalAlignment!=VerticalTextAlignment.Bottom) throw new InvalidOperationException("Stage 3D resize changed position or alignment.");
        _selectedId=clock.Id; RefreshInspector(); var clockComponent=clock.GetComponent<ClockComponent>()!; ClockFormatBox.Text="hh:mm tt"; WidgetCombo_Changed(ClockFormatBox,new RoutedEventArgs()); WidgetChanged(UpdateWidgetStyle(clock.Id,font:"Segoe UI",size:48,color:new RgbaColor(12,34,56,200),bold:true,alignment:MawgliWallpaper.Core.TextAlignment.Left,vertical:VerticalTextAlignment.Top),"Clock polished"); if (clockComponent.Format!="hh:mm tt" || clockComponent.Use24Hour || clockComponent.ShowSeconds || ClockCustomFormatPanel.Visibility!=Visibility.Collapsed) throw new InvalidOperationException("Stage 3D Clock dropdown smoke failed."); ClockFormatBox.Text="Custom..."; WidgetCombo_Changed(ClockFormatBox,new RoutedEventArgs()); ClockCustomFormatBox.Text="hh:mm:ss tt"; Inspector_Commit(ClockCustomFormatBox,new RoutedEventArgs()); if (clockComponent.Format!="hh:mm:ss tt" || ClockCustomFormatPanel.Visibility!=Visibility.Visible) throw new InvalidOperationException("Stage 3D custom Clock format smoke failed."); var clockPreview=_widgetPreviews[clock.Id]; var sceneBeforeTick=JsonSerializer.Serialize(_project.Scene); var undoBeforeTick=_sceneEditor.CanUndo; var redoBeforeTick=_sceneEditor.CanRedo; var clockBefore=clockPreview.Text; await Task.Delay(1100); UpdateWidgetPreviews(); if (JsonSerializer.Serialize(_project.Scene)!=sceneBeforeTick || _sceneEditor.CanUndo!=undoBeforeTick || _sceneEditor.CanRedo!=redoBeforeTick || !ReferenceEquals(clockPreview,_widgetPreviews[clock.Id])) throw new InvalidOperationException("Stage 3D Clock tick mutated Scene/Undo or recreated visual.");
        _selectedId=date.Id; RefreshInspector(); WidgetChanged(_sceneEditor.UpdateComponent<DateComponent>(date.Id,value=>{ value.Format="dd MMMM, yyyy"; value.Culture="uk-UA"; }),"Date polished"); WidgetChanged(UpdateWidgetStyle(date.Id,font:"Segoe UI",size:29,color:new RgbaColor(90,80,70,210),italic:true,underline:true,alignment:MawgliWallpaper.Core.TextAlignment.Center,vertical:VerticalTextAlignment.Center),"Date style polished"); var dateComponent=date.GetComponent<DateComponent>()!; if (WidgetFormatter.Date(dateComponent,new DateTime(2026,1,21))!="21 січня, 2026") throw new InvalidOperationException("Stage 3D Date culture/format smoke failed.");
        _selectedId=clock.Id; foreach (var horizontal in Enum.GetValues<MawgliWallpaper.Core.TextAlignment>()) { WidgetChanged(UpdateWidgetStyle(clock.Id,alignment:horizontal),"Alignment smoke"); if (_widgetPreviews[clock.Id].TextAlignment!=(horizontal switch { MawgliWallpaper.Core.TextAlignment.Left=>System.Windows.TextAlignment.Left,MawgliWallpaper.Core.TextAlignment.Right=>System.Windows.TextAlignment.Right,_=>System.Windows.TextAlignment.Center })) throw new InvalidOperationException($"Stage 3D horizontal alignment failed: {horizontal}."); }
        foreach (var vertical in Enum.GetValues<VerticalTextAlignment>()) { WidgetChanged(UpdateWidgetStyle(clock.Id,vertical:vertical),"Vertical alignment smoke"); if (_widgetPreviews[clock.Id].VerticalAlignment!=(vertical switch { VerticalTextAlignment.Top=>System.Windows.VerticalAlignment.Top,VerticalTextAlignment.Bottom=>System.Windows.VerticalAlignment.Bottom,_=>System.Windows.VerticalAlignment.Center })) throw new InvalidOperationException($"Stage 3D vertical alignment failed: {vertical}."); }
        var metrics=_dragProfiler.Snapshot(); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException("Stage 3D widget updates rebuilt Canvas or resources."); var path=Path.Combine(Path.GetTempPath(),$"mawgli-stage3d-{Guid.NewGuid():N}.mwp"); try { _archive.Save(_project,path); using var loaded=_archive.Load(path); var loadedText=loaded.Project.Scene.Objects.Single(item=>item.Id==text.Id).GetComponent<TextComponent>()!; var loadedClock=loaded.Project.Scene.Objects.Single(item=>item.Id==clock.Id).GetComponent<ClockComponent>()!; var loadedDate=loaded.Project.Scene.Objects.Single(item=>item.Id==date.Id).GetComponent<DateComponent>()!; if (loadedText.VerticalAlignment!=VerticalTextAlignment.Bottom || loadedText.FontFamily!="Definitely Missing Mawgli Font" || loadedClock.Format!="hh:mm:ss tt" || loadedDate.Culture!="uk-UA") throw new InvalidOperationException("Stage 3D serialization smoke failed."); } finally { if (File.Exists(path)) File.Delete(path); }
        return new { Zoom=100,Kind="Text + Clock + Date",ObjectCount=3,Operation="Stage3DWidgetPolishing",Mode="Inspector Enter + styles + RGBA + H/V alignment + font fallback + tick + transform + Save/Load",ClockChanged=clockBefore!=clockPreview.Text,Metrics=metrics };
    }
    private object RunGlobalTimelinePreviewSmoke()
    {
        _project=_archive.CreateProject("Global Timeline Preview"); _sceneEditor=new(_project.Scene); var a=_sceneEditor.AddText(); var b=_sceneEditor.AddText(); var c=_sceneEditor.AddText(); var staticItem=_sceneEditor.AddText(); _selectedId=a.Id; RefreshAll(); EnsureTimelineEditor();
        AnimationClip Animate(GameObject item,AnimationProperty property,double first,double last)
        {
            var clip=_timelineEditor!.CreateClip(item.Id,$"{item.Name} clip",2)!; _timelineEditor.AddOrUpdateKeyframe(item.Id,clip.Id,property,0,first); _timelineEditor.AddOrUpdateKeyframe(item.Id,clip.Id,property,2,last); return clip;
        }
        var clipA=Animate(a,AnimationProperty.PositionX,0,500); var clipB=Animate(b,AnimationProperty.Opacity,0,1); var clipC=Animate(c,AnimationProperty.Rotation,0,90); _timelinePlayer.SetClip(clipA); _timelinePlayer.Seek(0); _dragProfiler.Reset(); ApplyTimelinePreview();
        float X(GameObject item)=>(float)Canvas.GetLeft(_objectVisuals[item.Id]); float Opacity(GameObject item)=>(float)_objectVisuals[item.Id].Opacity; float Rotation(GameObject item)=>(float)((RotateTransform)((TransformGroup)_objectVisuals[item.Id].RenderTransform).Children[1]).Angle;
        if (X(a)!=0 || Opacity(b)!=0 || Rotation(c)!=0 || _timelinePlayer.IsPlaying || _timelinePlayer.CurrentTime!=0) throw new InvalidOperationException("Global Timeline initial/first-key state failed.");
        SelectCanvasObject(staticItem); if (X(a)!=0 || _timelinePlayer.CurrentTime!=0) throw new InvalidOperationException("Selection changed stopped first-key preview.");
        _timelinePlayer.SwitchClip(clipA); _timelinePlayer.Seek(1.5); ApplyTimelinePreview(); var seekX=X(a); SelectCanvasObject(staticItem); if (Math.Abs(_timelinePlayer.CurrentTime-1.5)>.00001 || Math.Abs(X(a)-seekX)>.01) throw new InvalidOperationException("Explicit Seek was reset by selection.");
        _timelinePlayer.Play(); _timelineTimestamp=Stopwatch.GetTimestamp(); _timelinePlayer.Update(.2); ApplyTimelinePreview(); var playingTime=_timelinePlayer.CurrentTime; SelectCanvasObject(staticItem); _timelinePlayer.Update(.2); ApplyTimelinePreview(); if (!_timelinePlayer.IsPlaying || _timelinePlayer.CurrentTime<=playingTime) throw new InvalidOperationException("Selection stopped global playback.");
        _timelinePlayer.Pause(); var pausedTime=_timelinePlayer.CurrentTime; var pausedX=X(a); SelectCanvasObject(b); if (_timelinePlayer.IsPlaying || Math.Abs(_timelinePlayer.CurrentTime-pausedTime)>.00001 || Math.Abs(X(a)-pausedX)>.01) throw new InvalidOperationException("Pause/selection did not preserve evaluated frame.");
        StopTimelinePreview(); SelectCanvasObject(staticItem); if (_timelinePlayer.CurrentTime!=0 || X(a)!=0 || Opacity(b)!=0 || Rotation(c)!=0) throw new InvalidOperationException("Stop/selection did not restore all first keyframes.");
        _timelinePlayer.SwitchClip(clipA); _timelinePlayer.Seek(1.25); _timelinePlayer.Play(); var added=_sceneEditor.AddText(); var addedClip=Animate(added,AnimationProperty.PositionX,10,210); _selectedId=added.Id; RefreshAll(); if (!_timelinePlayer.IsPlaying || Math.Abs(X(added)-135)>.01) throw new InvalidOperationException("Animated object added during playback was not evaluated at global CurrentTime.");
        StopTimelinePreview(); var stoppedAdded=_sceneEditor.AddText(); var stoppedClip=Animate(stoppedAdded,AnimationProperty.PositionX,25,225); _selectedId=stoppedAdded.Id; RefreshAll(); if (_timelinePlayer.IsPlaying || _timelinePlayer.CurrentTime!=0 || Math.Abs(X(stoppedAdded)-25)>.01) throw new InvalidOperationException("Animated object added while stopped was not evaluated at first key.");
        for (var index=0;index<50;index++) { var item=_sceneEditor.AddText(); Animate(item,AnimationProperty.PositionX,index,index+100); } RefreshAll(); _dragProfiler.Reset(); _timelinePlayer.Seek(1); ApplyTimelinePreview(); var metrics=_dragProfiler.Snapshot(); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException("50-object global Timeline evaluation rebuilt Scene visuals.");
        var path=Path.Combine(Path.GetTempPath(),$"mawgli-global-preview-{Guid.NewGuid():N}.mwp"); try { _archive.Save(_project,path); using var loaded=_archive.Load(path); _project=loaded.Project; _sceneEditor=new(_project.Scene); _selectedId=_project.Scene.Objects.First().Id; RefreshAll(); if (_timelinePlayer.IsPlaying || _timelinePlayer.CurrentTime!=0 || Math.Abs((float)Canvas.GetLeft(_objectVisuals[_selectedId.Value]))>.01) throw new InvalidOperationException("Open project did not initialize stopped preview at first key."); } finally { if (File.Exists(path)) File.Delete(path); }
        return new { Zoom=100,Kind="Multiple animated objects",ObjectCount=56,Operation="GlobalTimelinePreviewState",Mode="Open + selection + explicit Seek + Play + Pause + Stop + add while playing/stopped + Save/Load",Metrics=metrics };
    }
    private void AssertTimelineSeekVisual(GameObject item,AnimationClip clip,double time)
    {
        SeekTo(time); var expected=AnimationEvaluator.EvaluateTransform(clip,_timelinePlayer.CurrentTime,item,AnimationBaseTransform(item)); var visual=_objectVisuals[item.Id]; var group=(TransformGroup)visual.RenderTransform; var scale=(ScaleTransform)group.Children[0]; var rotation=(RotateTransform)group.Children[1];
        if (Math.Abs(Canvas.GetLeft(visual)-expected.Position.X)>.01 || Math.Abs(Canvas.GetTop(visual)-expected.Position.Y)>.01 || Math.Abs(scale.ScaleX-expected.Scale.X)>.01 || Math.Abs(scale.ScaleY-expected.Scale.Y)>.01 || Math.Abs(rotation.Angle-expected.Rotation)>.01 || Math.Abs(visual.Opacity-expected.Opacity)>.01) throw new InvalidOperationException($"Timeline visual differs from evaluation at {_timelinePlayer.CurrentTime}s.");
        if (Xbox.Text!=F(expected.Position.X) || Ybox.Text!=F(expected.Position.Y) || ScaleXbox.Text!=F(expected.Scale.X) || ScaleYbox.Text!=F(expected.Scale.Y) || RotationBox.Text!=F(expected.Rotation) || OpacityBox.Text!=F(expected.Opacity*100)) throw new InvalidOperationException($"Inspector differs from evaluation at {_timelinePlayer.CurrentTime}s.");
    }
    private object RunAnimatedSelectionRootCauseTrace(string tempImage)
    {
        _project=_archive.CreateProject("Animated selection root-cause trace"); _sceneEditor=new(_project.Scene); var item=_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Object A",new(256,256));
        item.Transform.Position=new(100,100); item.Transform.Scale=new(1,1); item.Transform.Rotation=0; item.Transform.Opacity=1; _selectedId=item.Id; RefreshAll(); EnsureTimelineEditor();
        var clip=_timelineEditor!.CreateClip(item.Id,"Selection trace",3)!; foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,0,item);
        var endpoint=new Transform { Position=new(800,500),Size=item.Transform.Size,Scale=new(2,.5f),Rotation=90,Opacity=.2f }; _sceneEditor.SetTransform(item.Id,endpoint); foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,3,item);
        _timelinePlayer.SetClip(clip); var retainedKey=clip.Tracks.First().Keyframes.Last().Id; _keyframeSelection.Click(retainedKey,false); var trace=new List<object>();
        (float X,float Y,float ScaleX,float ScaleY,float Rotation,float Opacity) VisualState()
        {
            var visual=_objectVisuals[item.Id]; var group=(TransformGroup)visual.RenderTransform; var scale=(ScaleTransform)group.Children[0]; var rotation=(RotateTransform)group.Children[1]; return ((float)Canvas.GetLeft(visual),(float)Canvas.GetTop(visual),(float)scale.ScaleX,(float)scale.ScaleY,(float)rotation.Angle,(float)visual.Opacity);
        }
        foreach (var time in new[] { 0d,.5,1,1.5,2,2.5,3 })
        {
            SeekTo(time); var evaluated=AnimationEvaluator.EvaluateTransform(clip,time,item,AnimationBaseTransform(item)); var before=VisualState(); var beforeScene=JsonSerializer.Serialize(_project.Scene); var beforeClip=JsonSerializer.Serialize(clip); var beforeBase=JsonSerializer.Serialize(AnimationBaseTransform(item)); var beforeKeys=_keyframeSelection.Ids.ToHashSet(); var canUndo=_sceneEditor.CanUndo; var canRedo=_sceneEditor.CanRedo;
            _selectedId=null; UpdateSelectionVisuals(); SelectCanvasObject(item); var clickPoint=new WpfPoint(evaluated.Position.X,evaluated.Position.Y); BeginTransform(item,TransformOperation.Move,clickPoint); ProcessTransformMove(new((float)clickPoint.X,(float)clickPoint.Y),TransformModifiers.None); var after=VisualState();
            trace.Add(new { Time=time,CurrentTime=_timelinePlayer.CurrentTime,Base=TraceTransform(AnimationBaseTransform(item).Position,AnimationBaseTransform(item).Scale,AnimationBaseTransform(item).Rotation,AnimationBaseTransform(item).Opacity),Evaluated=TraceTransform(evaluated.Position,evaluated.Scale,evaluated.Rotation,evaluated.Opacity),VisualBefore=TraceTransform(new(before.X,before.Y),new(before.ScaleX,before.ScaleY),before.Rotation,before.Opacity),VisualAfter=TraceTransform(new(after.X,after.Y),new(after.ScaleX,after.ScaleY),after.Rotation,after.Opacity),SelectedObject=_selectedId,SelectedKeyframes=_keyframeSelection.Ids.ToArray(),TransformEditingStarted=_transformEditingStarted });
            if (before!=after || Math.Abs(_timelinePlayer.CurrentTime-time)>.00001 || JsonSerializer.Serialize(_project.Scene)!=beforeScene || JsonSerializer.Serialize(clip)!=beforeClip || JsonSerializer.Serialize(AnimationBaseTransform(item))!=beforeBase || !_keyframeSelection.Ids.SetEquals(beforeKeys) || _sceneEditor.CanUndo!=canUndo || _sceneEditor.CanRedo!=canRedo || _transformEditingStarted) throw new InvalidOperationException($"Animated selection regression at {time}s.");
            _transformTool.End(); _dragging=false; _transformEditingStarted=false; _dragBefore=null; SceneCanvas.ReleaseMouseCapture();
        }
        var plain=_sceneEditor.AddText(); plain.Transform.Position=new(42,84); RefreshCanvas(); var plainScene=JsonSerializer.Serialize(_project.Scene); SelectCanvasObject(plain); BeginTransform(plain,TransformOperation.Move,new WpfPoint(42,84)); ProcessTransformMove(new(42,84),TransformModifiers.None); var plainVisual=_objectVisuals[plain.Id]; if (Canvas.GetLeft(plainVisual)!=42 || Canvas.GetTop(plainVisual)!=84 || JsonSerializer.Serialize(_project.Scene)!=plainScene || _transformEditingStarted) throw new InvalidOperationException("Non-animated click changed visual or Scene."); _transformTool.End(); _dragging=false; _transformEditingStarted=false; _dragBefore=null; SceneCanvas.ReleaseMouseCapture();
        return new { Zoom=100,Kind="Image + non-animated Text",ObjectCount=2,Operation="AnimatedSelectionRootCauseRegression",Mode="0, .5, 1, 1.5, 2, 2.5, 3 + zero-delta MouseMove",Trace=trace };
    }
    private object RunInspectorKeyframeCommitTrace()
    {
        _project=_archive.CreateProject("Inspector keyframe commit trace"); _sceneEditor=new(_project.Scene); var item=_sceneEditor.AddText(); item.Transform.Scale=new(1,1); item.Transform.Opacity=1; _selectedId=item.Id; RefreshAll(); EnsureTimelineEditor(); var clip=_timelineEditor!.CreateClip(item.Id,"Inspector",3)!; _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,0,item); _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,0,item); item.Transform.Scale=new(2,2); item.Transform.Opacity=.2f; _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Scale,3,item); _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,AnimationProperty.Opacity,3,item); _timelinePlayer.SetClip(clip); SeekTo(0); var trace=new List<object>();
        void Capture(string stage,AnimationProperty selectedProperty)
        {
            var current=TimelineClip!; var scaleKey=current.Tracks.First(track=>track.Property==AnimationProperty.Scale).Keyframes.First(key=>Math.Abs(key.Time)<.00001); var opacityKey=current.Tracks.First(track=>track.Property==AnimationProperty.Opacity).Keyframes.First(key=>Math.Abs(key.Time)<.00001); var evaluated=AnimationEvaluator.EvaluateTransform(current,_timelinePlayer.CurrentTime,item,AnimationBaseTransform(item)); var visual=_objectVisuals[item.Id]; var group=(TransformGroup)visual.RenderTransform; var scale=(ScaleTransform)group.Children[0]; trace.Add(new { Stage=stage,SelectedProperty=selectedProperty,CurrentTime=_timelinePlayer.CurrentTime,Base=TraceTransform(AnimationBaseTransform(item).Position,AnimationBaseTransform(item).Scale,AnimationBaseTransform(item).Rotation,AnimationBaseTransform(item).Opacity),Model=TraceTransform(item.Transform.Position,item.Transform.Scale,item.Transform.Rotation,item.Transform.Opacity),Evaluated=TraceTransform(evaluated.Position,evaluated.Scale,evaluated.Rotation,evaluated.Opacity),ScaleKey=new { X=scaleKey.Value,Y=scaleKey.ValueY },OpacityKey=opacityKey.Value,Inspector=new { ScaleX=ScaleXbox.Text,ScaleY=ScaleYbox.Text,Opacity=OpacityBox.Text },Visual=new { ScaleX=scale.ScaleX,ScaleY=scale.ScaleY,Opacity=visual.Opacity } });
        }
        void RaiseEnter(TextBox box,string text) { box.Focus(); box.Text=text; box.CaretIndex=box.Text.Length; var source=PresentationSource.FromVisual(box) ?? throw new InvalidOperationException("Inspector TextBox has no PresentationSource."); box.RaiseEvent(new WpfKeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Enter) { RoutedEvent=Keyboard.KeyDownEvent }); }
        _dragProfiler.Reset(); var scaleKeyId=clip.Tracks.First(track=>track.Property==AnimationProperty.Scale).Keyframes.First(key=>Math.Abs(key.Time)<.00001).Id; _selectedKeyProperty=AnimationProperty.Scale; _selectedKeyTime=0; _keyframeSelection.Clear(); _keyframeSelection.Click(scaleKeyId,false); Capture("SCALE_BEFORE_ENTER",AnimationProperty.Scale); RaiseEnter(ScaleXbox,"1,5"); Capture("SCALE_X_1_5_AFTER_ENTER",AnimationProperty.Scale); RaiseEnter(ScaleXbox,"0,75"); Capture("SCALE_X_0_75_AFTER_ENTER",AnimationProperty.Scale); RaiseEnter(ScaleXbox,"1,25"); RaiseEnter(ScaleYbox,"0,75"); Capture("SCALE_X_1_25_Y_0_75_AFTER_ENTER",AnimationProperty.Scale);
        clip=TimelineClip!; var opacityKeyId=clip.Tracks.First(track=>track.Property==AnimationProperty.Opacity).Keyframes.First(key=>Math.Abs(key.Time)<.00001).Id; _selectedKeyProperty=AnimationProperty.Opacity; _selectedKeyTime=0; _keyframeSelection.Clear(); _keyframeSelection.Click(opacityKeyId,false); Capture("OPACITY_BEFORE_ENTER",AnimationProperty.Opacity); RaiseEnter(OpacityBox,"50,0"); Capture("OPACITY_50_AFTER_ENTER",AnimationProperty.Opacity);
        clip=TimelineClip!; var scaleKey=clip.Tracks.First(track=>track.Property==AnimationProperty.Scale).Keyframes.First(key=>Math.Abs(key.Time)<.00001); var opacityKey=clip.Tracks.First(track=>track.Property==AnimationProperty.Opacity).Keyframes.First(key=>Math.Abs(key.Time)<.00001); if (Math.Abs(scaleKey.Value-1.25)>.00001 || Math.Abs((scaleKey.ValueY??0)-.75)>.00001 || Math.Abs(opacityKey.Value-.5)>.00001) throw new InvalidOperationException("Localized Inspector values were not stored in selected Keyframes.");
        _timelinePlayer.Play(clip); _timelinePlayer.Update(1); ApplyTimelinePreview(); StopTimelinePreview(); var stopped=AnimationEvaluator.EvaluateTransform(TimelineClip!,0,item,AnimationBaseTransform(item)); if (Math.Abs(stopped.Scale.X-1.25)>.00001 || Math.Abs(stopped.Scale.Y-.75)>.00001 || Math.Abs(stopped.Opacity-.5)>.00001 || Math.Abs(_timelinePlayer.CurrentTime)>.00001) throw new InvalidOperationException("Play/Stop lost Inspector Keyframe edits."); Capture("AFTER_PLAY_STOP",AnimationProperty.Opacity);
        _keyframeSelection.Clear(); _selectedKeyProperty=null; _selectedKeyTime=null; SeekTo(1.5); var keysBefore=TimelineClip!.Tracks.Sum(track=>track.Keyframes.Count); RaiseEnter(ScaleXbox,"1,4"); var currentItem=_project.Scene.Objects.Single(candidate=>candidate.Id==item.Id); var actualBase=AnimationBaseTransform(currentItem).Scale.X; var actualModel=currentItem.Transform.Scale.X; var actualVisual=((ScaleTransform)((TransformGroup)_objectVisuals[item.Id].RenderTransform).Children[0]).ScaleX; var expectedVisual=AnimationEvaluator.EvaluateTransform(TimelineClip,_timelinePlayer.CurrentTime,currentItem,AnimationBaseTransform(currentItem)).Scale.X; if (TimelineClip!.Tracks.Sum(track=>track.Keyframes.Count)!=keysBefore || Math.Abs(actualBase-1.4)>.00001 || Math.Abs(actualModel-1.4)>.00001 || Math.Abs(actualVisual-expectedVisual)>.00001) throw new InvalidOperationException($"Between-key Inspector edit did not preserve Base + Timeline evaluation: base={actualBase}, model={actualModel}, visual={actualVisual}/{expectedVisual}, keys={TimelineClip.Tracks.Sum(track=>track.Keyframes.Count)}/{keysBefore}."); var metrics=_dragProfiler.Snapshot(); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException("Inspector keyframe editing rebuilt visuals."); return new { Zoom=100,Kind="Text",ObjectCount=1,Operation="InspectorKeyframeCommitRegression",Mode="Scale X/Y + Opacity; localized routed Enter; repeated edits; Play/Stop; between keys",Trace=trace,Metrics=metrics };
    }
    private object RunStage4B2EditingSmoke(string tempImage)
    {
        _project=_archive.CreateProject("Stage 4B.2 smoke"); _sceneEditor=new(_project.Scene); var item=_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Animated Image",new(256,256)); item.Transform.Position=new(100,100); item.Transform.Scale=new(1,1); item.Transform.Rotation=0; item.Transform.Opacity=1; _selectedId=item.Id; RefreshAll(); EnsureTimelineEditor(); var clip=_timelineEditor!.CreateClip(item.Id,"Stage 4B.2",3)!; clip.Loop=true;
        foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,0,item); item.Transform.Position=new(800,500); item.Transform.Scale=new(2,.5f); item.Transform.Rotation=90; item.Transform.Opacity=.2f; foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,3,item); _timelineEditor.AddOrUpdateKeyframe(item.Id,clip.Id,AnimationProperty.Rotation,1,30);
        _dragProfiler.Reset(); var rotationMiddle=clip.Tracks.First(track=>track.Property==AnimationProperty.Rotation).Keyframes.First(key=>Math.Abs(key.Time-1)<.00001); if (!_timelineEditor.MoveKeyframes(item.Id,clip.Id,[rotationMiddle.Id],.37) || Math.Abs(rotationMiddle.Time-1.37)>.00001) throw new InvalidOperationException("Stage 4B.2 precise keyframe move failed.");
        var sourceIds=clip.Tracks.Where(track=>track.Property is AnimationProperty.Scale or AnimationProperty.Opacity).Select(track=>track.Keyframes.First(key=>Math.Abs(key.Time)<.00001).Id).ToArray(); var clipboard=_timelineEditor.CopyKeyframes(item.Id,clip.Id,sourceIds) ?? throw new InvalidOperationException("Stage 4B.2 Copy failed."); var pasted=_timelineEditor.PasteKeyframes(item.Id,clip.Id,clipboard,1.5); if (pasted.Count!=2 || pasted.Any(id=>sourceIds.Contains(id))) throw new InvalidOperationException("Stage 4B.2 Paste did not create independent keys."); var duplicated=_timelineEditor.DuplicateKeyframes(item.Id,clip.Id,pasted,.5); if (duplicated.Count!=2) throw new InvalidOperationException("Stage 4B.2 Duplicate failed."); if (!_timelineEditor.DeleteKeyframes(item.Id,clip.Id,duplicated)) throw new InvalidOperationException("Stage 4B.2 Delete failed."); if (!_sceneEditor.Undo() || !TimelineClip!.Tracks.SelectMany(track=>track.Keyframes).Any(key=>duplicated.Contains(key.Id))) throw new InvalidOperationException("Stage 4B.2 Delete Undo failed."); if (!_sceneEditor.Redo() || TimelineClip!.Tracks.SelectMany(track=>track.Keyframes).Any(key=>duplicated.Contains(key.Id))) throw new InvalidOperationException("Stage 4B.2 Delete Redo failed."); if (!_sceneEditor.Undo()) throw new InvalidOperationException("Stage 4B.2 restore before serialization failed.");
        clip=TimelineClip!; _timelinePlayer.SetClip(clip); SeekTo(1.5); _timelinePlayer.Play(); _timelinePlayer.Update(.25); _timelinePlayer.Pause(); var pausedTime=_timelinePlayer.CurrentTime; if (pausedTime<=1.5) throw new InvalidOperationException("Stage 4B.2 Play/Pause failed."); StopTimelinePreview(); if (Math.Abs(_timelinePlayer.CurrentTime)>.00001) throw new InvalidOperationException("Stage 4B.2 Stop failed."); SeekTo(2.5); if (Math.Abs(_timelinePlayer.CurrentTime-2.5)>.00001) throw new InvalidOperationException("Stage 4B.2 Seek failed.");
        var metrics=_dragProfiler.Snapshot(); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException("Stage 4B.2 Timeline editing rebuilt Scene visuals."); var archivePath=Path.Combine(Path.GetTempPath(),$"mawgli-stage4b2-{Guid.NewGuid():N}.mwp"); try { _archive.Save(_project,archivePath); using var loaded=_archive.Load(archivePath); var restored=loaded.Project.Scene.Objects.Single(objectItem=>objectItem.Id==item.Id); var restoredClip=restored.GetComponent<AnimationComponent>()!.Clips.Single(candidate=>candidate.Id==clip.Id); if (restoredClip.Duration!=3 || !restoredClip.Loop || restoredClip.Tracks.Count!=4 || restoredClip.Tracks.SelectMany(track=>track.Keyframes).Any(key=>key.Id==Guid.Empty) || !restoredClip.Tracks.First(track=>track.Property==AnimationProperty.Rotation).Keyframes.Any(key=>Math.Abs(key.Time-1.37)<.00001)) throw new InvalidOperationException("Stage 4B.2 serialization round-trip failed."); } finally { if (File.Exists(archivePath)) File.Delete(archivePath); }
        return new { Zoom=100,Kind="Image",ObjectCount=1,Operation="Stage4B2EditingAndSerialization",Mode="Add/Move/Copy/Paste/Duplicate/Delete/Undo/Redo/Play/Pause/Seek/Stop/Save/Load",Metrics=metrics };
    }
    private object RunAnimatedDragRootCauseTrace(string tempImage)
    {
        var trace=new List<object>(); var operations=new[] { ("Move",TransformOperation.Move,TransformModifiers.None),("Resize",TransformOperation.BottomRight,TransformModifiers.None),("AltResize",TransformOperation.BottomRight,TransformModifiers.Alt),("CtrlResize",TransformOperation.BottomRight,TransformModifiers.Control),("AltCtrlResize",TransformOperation.BottomRight,TransformModifiers.Alt|TransformModifiers.Control),("Rotation",TransformOperation.Rotate,TransformModifiers.None) };
        foreach (var time in new[] { 0d,.5,1.5,2.5,3 }) foreach (var operation in operations)
        {
            _project=_archive.CreateProject($"Animated drag {operation.Item1} {time}"); _sceneEditor=new(_project.Scene); var item=_sceneEditor.AddImage(_archive.ImportAsset(_project,tempImage),"Object A",new(256,256)); item.Transform.Position=new(100,100); item.Transform.Scale=new(1,1); item.Transform.Rotation=0; item.Transform.Opacity=1; _selectedId=item.Id; RefreshAll(); EnsureTimelineEditor(); var clip=_timelineEditor!.CreateClip(item.Id,"Drag",3)!; foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,0,item); var endpoint=new Transform { Position=new(800,500),Size=item.Transform.Size,Scale=new(2,.5f),Rotation=90,Opacity=.2f }; _sceneEditor.SetTransform(item.Id,endpoint); foreach (var property in new[] { AnimationProperty.Position,AnimationProperty.Scale,AnimationProperty.Rotation,AnimationProperty.Opacity }) _timelineEditor.AddOrUpdateTransformKeyframe(item.Id,clip.Id,property,3,item); _timelinePlayer.SetClip(clip); SeekTo(time);
            var evaluated=AnimationEvaluator.EvaluateTransform(clip,time,item,AnimationBaseTransform(item)); var keysBefore=JsonSerializer.Serialize(clip.Tracks.SelectMany(track=>track.Keyframes)); var visual=_objectVisuals[item.Id]; var before=new Vector2((float)Canvas.GetLeft(visual),(float)Canvas.GetTop(visual)); var center=new Vector2(evaluated.Position.X+evaluated.Size.X/2,evaluated.Position.Y+evaluated.Size.Y/2); var start=operation.Item2==TransformOperation.Rotate ? new Vector2(center.X+100,center.Y) : operation.Item2==TransformOperation.Move ? evaluated.Position : new Vector2(evaluated.Position.X+evaluated.Size.X,evaluated.Position.Y+evaluated.Size.Y); var dragX=(float)SystemParameters.MinimumHorizontalDragDistance+1; var dragY=(float)SystemParameters.MinimumVerticalDragDistance+1; Vector2 next; if (operation.Item2==TransformOperation.Rotate) { var radians=6*MathF.PI/180; next=new(center.X+100*MathF.Cos(radians),center.Y+100*MathF.Sin(radians)); } else next=new(start.X+dragX,start.Y+dragY);
            _dragProfiler.Reset(); SelectCanvasObject(item); BeginTransform(item,operation.Item2,new WpfPoint(start.X,start.Y)); var begin=new Vector2((float)Canvas.GetLeft(visual),(float)Canvas.GetTop(visual)); ProcessTransformMove(next,operation.Item3); var after=new Vector2((float)Canvas.GetLeft(visual),(float)Canvas.GetTop(visual)); var afterState=EvaluatedTransform.FromBase(item.Transform); var metrics=_dragProfiler.Snapshot(); if (begin!=before || Math.Abs(_timelinePlayer.CurrentTime-time)>.00001 || JsonSerializer.Serialize(clip.Tracks.SelectMany(track=>track.Keyframes))!=keysBefore || Math.Abs(after.X-800)<.01 && time<3 || Math.Abs(after.Y-500)<.01 && time<3) throw new InvalidOperationException($"Animated {operation.Item1} started from the last Keyframe at {time}s."); if (operation.Item2==TransformOperation.Move && (Math.Abs(after.X-(evaluated.Position.X+dragX))>.01 || Math.Abs(after.Y-(evaluated.Position.Y+dragY))>.01)) throw new InvalidOperationException($"Animated Move did not start from evaluated state at {time}s: evaluated={evaluated.Position}, after={after}, delta=({dragX},{dragY}), editing={_transformEditingStarted}."); if (metrics.CanvasRebuilds!=0 || metrics.VisualsCreated!=0 || metrics.BitmapLoads!=0) throw new InvalidOperationException($"Animated {operation.Item1} rebuilt visuals at {time}s.");
            trace.Add(new { Time=time,Operation=operation.Item1,CurrentTime=_timelinePlayer.CurrentTime,Evaluated=TraceTransform(evaluated.Position,evaluated.Scale,evaluated.Rotation,evaluated.Opacity),VisualBefore=new { X=before.X,Y=before.Y },VisualAfterBegin=new { X=begin.X,Y=begin.Y },TransformAfterFirstMove=TraceTransform(afterState.Position,afterState.Scale,afterState.Rotation,afterState.Opacity),Metrics=metrics }); _transformTool.End(); _dragging=false; _transformEditingStarted=false; _dragBefore=null; SceneCanvas.ReleaseMouseCapture();
        }
        return new { Zoom=100,Kind="Image",ObjectCount=1,Operation="AnimatedDragRootCauseRegression",Mode="Move/Resize/ALT/CTRL/ALT+CTRL/Rotation at 0/.5/1.5/2.5/3",Trace=trace };
    }
    private static object TraceTransform(Vector2 position,Vector2 scale,float rotation,float opacity) => new { PositionX=position.X,PositionY=position.Y,ScaleX=scale.X,ScaleY=scale.Y,Rotation=rotation,Opacity=opacity };
    private void AssertCanvasSelectionPreservesPreview(GameObject item,AnimationClip clip,double time)
    {
        _timelinePlayer.SetClip(clip); SeekTo(time); var expected=AnimationEvaluator.EvaluateTransform(clip,time,item,AnimationBaseTransform(item)); var visual=_objectVisuals[item.Id]; var beforeScene=JsonSerializer.Serialize(_project.Scene); var beforeClip=JsonSerializer.Serialize(clip); var beforeBase=JsonSerializer.Serialize(AnimationBaseTransform(item)); var beforeKeys=_keyframeSelection.Ids.ToHashSet(); var canUndo=_sceneEditor.CanUndo; var canRedo=_sceneEditor.CanRedo; _selectedId=null; UpdateSelectionVisuals();
        SelectCanvasObject(item); BeginTransform(item,TransformOperation.Move,new WpfPoint(expected.Position.X,expected.Position.Y)); ProcessTransformMove(new(expected.Position.X,expected.Position.Y),TransformModifiers.None);
        var group=(TransformGroup)visual.RenderTransform; var scale=(ScaleTransform)group.Children[0]; var rotation=(RotateTransform)group.Children[1]; if (Math.Abs(_timelinePlayer.CurrentTime-time)>.00001 || Math.Abs(Canvas.GetLeft(visual)-expected.Position.X)>.01 || Math.Abs(Canvas.GetTop(visual)-expected.Position.Y)>.01 || Math.Abs(scale.ScaleX-expected.Scale.X)>.01 || Math.Abs(scale.ScaleY-expected.Scale.Y)>.01 || Math.Abs(rotation.Angle-expected.Rotation)>.01 || Math.Abs(visual.Opacity-expected.Opacity)>.01) throw new InvalidOperationException($"Canvas selection changed evaluated visual at {time}s.");
        if (_transformEditingStarted || JsonSerializer.Serialize(_project.Scene)!=beforeScene || JsonSerializer.Serialize(clip)!=beforeClip || JsonSerializer.Serialize(AnimationBaseTransform(item))!=beforeBase || !_keyframeSelection.Ids.SetEquals(beforeKeys) || _sceneEditor.CanUndo!=canUndo || _sceneEditor.CanRedo!=canRedo || Xbox.Text!=F(expected.Position.X) || Ybox.Text!=F(expected.Position.Y) || ScaleXbox.Text!=F(expected.Scale.X) || ScaleYbox.Text!=F(expected.Scale.Y) || RotationBox.Text!=F(expected.Rotation) || OpacityBox.Text!=F(expected.Opacity*100)) throw new InvalidOperationException($"Canvas selection mutated model, history, Timeline selection, or Inspector at {time}s.");
        _transformTool.End(); _dragging=false; _transformEditingStarted=false; _dragBefore=null; SceneCanvas.ReleaseMouseCapture();
    }
    private void SetDirty(bool value) { _dirty = value; DirtyText.Text = value ? "Unsaved *" : "Saved"; UpdateTitle(); }
    private void UpdateTitle() => Title = $"Mawgli Wallpaper Editor — {_project.Name}{(_dirty ? " *" : string.Empty)}";
    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static bool TryParseInspectorFloat(string text,out float value)
    {
        if (float.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out value) || float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)) return true;
        return float.TryParse(text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value);
    }
    private static string FriendlyName(string value) => string.IsNullOrWhiteSpace(value) ? "Image" : char.ToUpperInvariant(value[0]) + value[1..];
    private static BitmapImage LoadBitmap(string path) { var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(path); image.EndInit(); image.Freeze(); return image; }
    private BitmapSource LoadBitmapCached(string path) { if (_bitmapCache.TryGetValue(path, out var cached)) return cached; var image = LoadBitmap(path); _bitmapCache[path] = image; if (_profilingEnabled) _dragProfiler.BitmapLoaded(); return image; }
    private BitmapSource LoadAssetBitmap(Guid assetId,string path) => _assetBitmapCache.Get(assetId,()=>LoadBitmapCached(path));
    private void ClearBitmapCaches() { _assetBitmapCache.Clear(); _bitmapCache.Clear(); }
    private static string RuntimePath() => Path.Combine(AppContext.BaseDirectory, "MawgliWallpaper.Runtime.exe");
    private sealed record MonitorChoice(string Label, string? DeviceName);
    private sealed record AssetDragPayload(Guid Id, bool IsFolder);
    private sealed record AssetBrowserEntry(Asset? Asset, AssetFolder? Folder, BitmapSource? Thumbnail, string Icon, string IconBrush, string Name, string Location, double Indent, bool IsFolder, bool HasChildren, bool IsExpanded)
    {
        public static AssetBrowserEntry ForFolder(AssetFolder folder, int depth, bool hasChildren, bool isExpanded) => new(null, folder, null, "▰", FolderBrush(folder.Color), folder.Name, string.Empty, depth * 16, true, hasChildren, isExpanded);
        public static AssetBrowserEntry ForAsset(Asset asset, BitmapSource? thumbnail, int depth, string location) => new(asset, null, thumbnail, string.Empty, "Transparent", asset.Name, location, depth * 16, false, false, false);
        private static string FolderBrush(AssetFolderColor color) => color switch { AssetFolderColor.Green => "#68A889", AssetFolderColor.Yellow => "#C7AE62", AssetFolderColor.Orange => "#C58A5C", AssetFolderColor.Red => "#B96E73", AssetFolderColor.Purple => "#9479B8", AssetFolderColor.Blue => "#648EB8", _ => "#73869E" };
    }
}
