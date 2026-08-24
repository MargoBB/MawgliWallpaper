using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
using Transform = MawgliWallpaper.Core.Transform;
using MessageBox = System.Windows.MessageBox;

namespace MawgliWallpaper.Editor;

public partial class MainWindow : Window
{
    private readonly ProjectArchive _archive = new();
    private WallpaperProject _project;
    private SceneEditor _sceneEditor;
    private LoadedProject? _loaded;
    private string? _projectPath;
    private Guid? _selectedId;
    private Guid? _lastAffectedId;
    private bool _dirty;
    private bool _updatingInspector;
    private bool _dragging;
    private WpfPoint _dragStart;
    private Vector2 _dragObjectStart;
    private Scene? _dragBefore;
    private FrameworkElement? _dragElement;

    public MainWindow()
    {
        InitializeComponent();
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene);
        var monitors = new List<MonitorChoice> { new("All Monitors", null) };
        monitors.AddRange(System.Windows.Forms.Screen.AllScreens.Select((screen, index) => new MonitorChoice($"Monitor {index}: {screen.DeviceName}", screen.DeviceName)));
        MonitorSelector.ItemsSource = monitors; RefreshAll("New scene");
    }

    private GameObject? Selected => _selectedId is Guid id ? _project.Scene.Objects.FirstOrDefault(x => x.Id == id) : null;

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; _loaded?.Dispose(); _loaded = null; _projectPath = null; _selectedId = null;
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene); SetDirty(false); RefreshAll("New scene");
    }

    private void AddImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Static Images|*.png;*.jpg;*.jpeg;*.bmp" }; if (dialog.ShowDialog() != true) return;
        var bitmap = LoadBitmap(dialog.FileName); var asset = _archive.ImportAsset(_project, dialog.FileName); var name = FriendlyName(Path.GetFileNameWithoutExtension(dialog.FileName));
        var item = _sceneEditor.AddImage(asset, name, new Vector2(bitmap.PixelWidth, bitmap.PixelHeight)); _selectedId = item.Id; SetDirty(true); RefreshAll($"Added object: {item.Name}");
    }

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
        if (_projectPath is null)
        {
            var dialog = new SaveFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp", DefaultExt = ".mwp", FileName = _project.Name };
            if (dialog.ShowDialog() != true) return false; _projectPath = dialog.FileName;
        }
        _archive.Save(_project, _projectPath); SetDirty(false); StatusText.Text = $"Saved: {_projectPath}"; return true;
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return; var dialog = new OpenFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp" }; if (dialog.ShowDialog() != true) return;
        var next = _archive.Load(dialog.FileName); _loaded?.Dispose(); _loaded = next; _project = next.Project; _sceneEditor = new(_project.Scene); _projectPath = dialog.FileName;
        _selectedId = _project.Scene.Objects.FirstOrDefault()?.Id; SetDirty(false); RefreshAll($"Loaded: {_project.Name}");
    }

    private void Hierarchy_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HierarchyList.SelectedItem is not GameObject item || _selectedId == item.Id) return; _selectedId = item.Id; RefreshCanvas(); RefreshInspector(); StatusText.Text = $"Selected: {item.Name}";
    }

    private void RefreshAll(string? status = null)
    {
        HierarchyList.ItemsSource = null; HierarchyList.ItemsSource = _project.Scene.Objects;
        if (_selectedId is Guid id) HierarchyList.SelectedItem = _project.Scene.Objects.FirstOrDefault(x => x.Id == id);
        SceneCanvas.Width = _project.Resolution.Width; SceneCanvas.Height = _project.Resolution.Height;
        RefreshCanvas(); RefreshInspector(); UndoButton.IsEnabled = _sceneEditor.CanUndo; RedoButton.IsEnabled = _sceneEditor.CanRedo;
        if (status is not null) StatusText.Text = status; UpdateTitle();
    }

    private void RefreshCanvas()
    {
        SceneCanvas.Children.Clear();
        foreach (var item in _project.Scene.Objects.Where(x => x.Enabled))
        {
            var imageComponent = item.GetComponent<ImageComponent>(); if (imageComponent is null || !imageComponent.Enabled) continue;
            FrameworkElement content;
            if (_archive.TryResolveAsset(_project, imageComponent.AssetPath, out var path))
                content = new System.Windows.Controls.Image { Source = LoadBitmap(path), Stretch = Stretch.Fill };
            else content = new Border { Background = Brushes.DarkRed, Child = new TextBlock { Text = $"Missing Asset\n{imageComponent.AssetPath}", Foreground = Brushes.White, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var t = item.Transform; var border = new Border
            {
                Width = Math.Max(1, t.Size.X), Height = Math.Max(1, t.Size.Y), Child = content, Opacity = Math.Clamp(t.Opacity, 0, 1),
                BorderBrush = item.Id == _selectedId ? Brushes.Gold : Brushes.Transparent, BorderThickness = item.Id == _selectedId ? new Thickness(3) : new Thickness(0),
                RenderTransformOrigin = new WpfPoint(.5, .5), Tag = item.Id, Cursor = Cursors.SizeAll
            };
            var transforms = new TransformGroup(); transforms.Children.Add(new ScaleTransform(t.Scale.X, t.Scale.Y)); transforms.Children.Add(new RotateTransform(t.Rotation)); border.RenderTransform = transforms;
            Canvas.SetLeft(border, t.Position.X); Canvas.SetTop(border, t.Position.Y); border.MouseLeftButtonDown += CanvasObject_MouseDown; border.MouseMove += CanvasObject_MouseMove; border.MouseLeftButtonUp += CanvasObject_MouseUp;
            SceneCanvas.Children.Add(border);
        }
    }

    private void CanvasObject_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Guid id } element) return; _selectedId = id; _dragging = true; _dragElement = element; _dragStart = e.GetPosition(SceneCanvas); _dragObjectStart = Selected!.Transform.Position; _dragBefore = _sceneEditor.Capture();
        element.CaptureMouse();
        foreach (var child in SceneCanvas.Children.OfType<Border>()) { var selected = child.Tag is Guid childId && childId == id; child.BorderBrush = selected ? Brushes.Gold : Brushes.Transparent; child.BorderThickness = selected ? new Thickness(3) : new Thickness(0); }
        HierarchyList.SelectedItem = Selected; RefreshInspector(); StatusText.Text = $"Selected: {Selected.Name}"; e.Handled = true;
    }
    private void CanvasObject_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed || Selected is not { } item) return; var point = e.GetPosition(SceneCanvas);
        item.Transform.Position = new Vector2(_dragObjectStart.X + (float)(point.X - _dragStart.X), _dragObjectStart.Y + (float)(point.Y - _dragStart.Y));
        if (_dragElement is not null) { Canvas.SetLeft(_dragElement, item.Transform.Position.X); Canvas.SetTop(_dragElement, item.Transform.Position.Y); } RefreshInspector();
    }
    private void CanvasObject_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return; _dragging = false; _dragElement?.ReleaseMouseCapture(); _dragElement = null; if (_dragBefore is not null) _sceneEditor.CommitExternalChange(_dragBefore); _dragBefore = null;
        SetDirty(true); RefreshAll("Object moved"); e.Handled = true;
    }

    private void RefreshInspector()
    {
        _updatingInspector = true; var item = Selected; NoSelectionText.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed; InspectorPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is not null)
        {
            NameBox.Text = item.Name; Xbox.Text = F(item.Transform.Position.X); Ybox.Text = F(item.Transform.Position.Y); WidthBox.Text = F(item.Transform.Size.X); HeightBox.Text = F(item.Transform.Size.Y);
            RotationBox.Text = F(item.Transform.Rotation); OpacityBox.Text = F(item.Transform.Opacity * 100);
        }
        _updatingInspector = false;
    }
    private void Inspector_KeyDown(object sender, WpfKeyEventArgs e) { if (e.Key == Key.Enter) { Inspector_Commit(sender, e); Keyboard.ClearFocus(); e.Handled = true; } }
    private void Inspector_Commit(object sender, RoutedEventArgs e)
    {
        if (_updatingInspector || sender is not TextBox box || Selected is not { } item) return;
        if ((string?)box.Tag == "Name") { if (_sceneEditor.Rename(item.Id, box.Text)) { SetDirty(true); RefreshAll("Object renamed"); } return; }
        if (!float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) { RefreshInspector(); return; }
        var source = item.Transform; var changed = new Transform { Position = source.Position, Size = source.Size, Scale = source.Scale, Rotation = source.Rotation, Opacity = source.Opacity };
        switch ((string?)box.Tag)
        {
            case "X": changed.Position = new(value, changed.Position.Y); break; case "Y": changed.Position = new(changed.Position.X, value); break;
            case "Width": changed.Size = new(Math.Max(1, value), changed.Size.Y); break; case "Height": changed.Size = new(changed.Size.X, Math.Max(1, value)); break;
            case "Rotation": changed.Rotation = value; break; case "Opacity": changed.Opacity = Math.Clamp(value / 100, 0, 1); break; default: return;
        }
        if (_sceneEditor.SetTransform(item.Id, changed)) { SetDirty(true); RefreshAll($"Updated {box.Tag}"); }
    }

    private void Window_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key == Key.Z) { Undo(); e.Handled = true; } else if (e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.D) { Duplicate_Click(sender, e); e.Handled = true; } else if (e.Key == Key.S) { SaveProject(); e.Handled = true; }
        }
        else if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox)) { Delete_Click(sender, e); e.Handled = true; }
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
    private void Window_Closing(object? sender, CancelEventArgs e) { if (!ConfirmDiscard()) e.Cancel = true; else _loaded?.Dispose(); }
    private void SetDirty(bool value) { _dirty = value; DirtyText.Text = value ? "Unsaved *" : "Saved"; UpdateTitle(); }
    private void UpdateTitle() => Title = $"Mawgli Wallpaper Editor — {_project.Name}{(_dirty ? " *" : string.Empty)}";
    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string FriendlyName(string value) => string.IsNullOrWhiteSpace(value) ? "Image" : char.ToUpperInvariant(value[0]) + value[1..];
    private static BitmapImage LoadBitmap(string path) { var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(path); image.EndInit(); image.Freeze(); return image; }
    private static string RuntimePath() => Path.Combine(AppContext.BaseDirectory, "MawgliWallpaper.Runtime.exe");
    private sealed record MonitorChoice(string Label, string? DeviceName);
}
