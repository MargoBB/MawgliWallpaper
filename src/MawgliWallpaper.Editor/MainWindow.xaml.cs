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
    private WpfPoint _hierarchyDragStart;
    private Guid? _hierarchyDragId;
    private WpfListBoxItem? _dropIndicator;
    private int _dropInsertionIndex;
    private readonly EditorDragProfiler _dragProfiler = new();
    private bool _profilingEnabled;

    public MainWindow()
    {
        InitializeComponent();
        _project = _archive.CreateProject("Untitled"); _sceneEditor = new(_project.Scene);
        var monitors = new List<MonitorChoice> { new("All Monitors", null) };
        monitors.AddRange(System.Windows.Forms.Screen.AllScreens.Select((screen, index) => new MonitorChoice($"Monitor {index}: {screen.DeviceName}", screen.DeviceName)));
        MonitorSelector.ItemsSource = monitors; _widgetTimer.Tick += (_, _) => { UpdateWidgetPreviews(); UpdatePerformanceOverlay(); }; _widgetTimer.Start();
        SceneCanvas.LayoutUpdated += (_, _) => { if (_profilingEnabled) _dragProfiler.LayoutUpdated(); }; CompositionTarget.Rendering += CompositionTarget_Rendering; RefreshAll("New scene");
        if (Environment.GetEnvironmentVariable("MAWGLI_EDITOR_DIAGNOSTICS_OUTPUT") is { Length: > 0 } output) Loaded += async (_, _) => await RunAutomatedDiagnosticsAsync(output);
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
        ClearDropIndicator(); if (e.Data.GetData(typeof(Guid)) is not Guid id || !_sceneEditor.Reorder(id, _dropInsertionIndex)) return;
        _selectedId = id; SetDirty(true); RefreshAll("Z-order changed"); e.Handled = true;
    }
    private void ClearDropIndicator() { if (_dropIndicator is not null) { _dropIndicator.BorderBrush = null; _dropIndicator.BorderThickness = new Thickness(0); _dropIndicator = null; } }
    private static WpfListBoxItem? FindListItem(DependencyObject? source) { while (source is not null && source is not WpfListBoxItem) source = VisualTreeHelper.GetParent(source); return source as WpfListBoxItem; }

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
        SceneCanvas.Children.Clear(); _widgetPreviews.Clear();
        foreach (var item in _project.Scene.Objects.Where(x => x.Enabled))
        {
            FrameworkElement content;
            var imageComponent = item.GetComponent<ImageComponent>();
            if (imageComponent is { Enabled: true })
            {
                if (_archive.TryResolveAsset(_project, imageComponent.AssetPath, out var path)) content = new System.Windows.Controls.Image { Source = LoadBitmap(path), Stretch = Stretch.Fill };
                else content = new Border { Background = Brushes.DarkRed, Child = new TextBlock { Text = $"Missing Asset\n{imageComponent.AssetPath}", Foreground = Brushes.White, TextAlignment = System.Windows.TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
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
            Canvas.SetLeft(border, t.Position.X); Canvas.SetTop(border, t.Position.Y); border.MouseLeftButtonDown += CanvasObject_MouseDown;
            SceneCanvas.Children.Add(border);
        }
        if (Selected is { Enabled: true } selected) AddTransformHandles(selected);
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
        _selectedId = id; BeginTransform(item, TransformOperation.Move, e.GetPosition(SceneCanvas)); HierarchyList.SelectedItem = item; RefreshCanvas(); RefreshInspector(); StatusText.Text = $"Selected: {item.Name}"; e.Handled = true;
    }
    private void TransformHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TransformOperation operation } || Selected is not { } item) return; BeginTransform(item, operation, e.GetPosition(SceneCanvas)); e.Handled = true;
    }
    private void BeginTransform(GameObject item, TransformOperation operation, WpfPoint point)
    {
        _dragging = true; _dragBefore = _sceneEditor.Capture(); _transformTool.Begin(item, operation, new Vector2((float)point.X, (float)point.Y)); SceneCanvas.CaptureMouse();
    }
    private void SceneCanvas_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return; var point = e.GetPosition(SceneCanvas); var modifiers = TransformModifiers.None; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= TransformModifiers.Alt; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= TransformModifiers.Control;
        ProcessTransformMove(new Vector2((float)point.X, (float)point.Y), modifiers); e.Handled = true;
    }
    private void ProcessTransformMove(Vector2 point, TransformModifiers modifiers)
    {
        if (!_profilingEnabled) { _transformTool.Update(point, modifiers); RefreshCanvas(); RefreshInspector(); return; }
        var allocated = GC.GetAllocatedBytesForCurrentThread(); var total = Stopwatch.GetTimestamp(); var stage = total; _transformTool.Update(point, modifiers); var transform = Stopwatch.GetTimestamp() - stage;
        stage = Stopwatch.GetTimestamp(); RefreshCanvas(); var canvas = Stopwatch.GetTimestamp() - stage; stage = Stopwatch.GetTimestamp(); RefreshInspector(); var inspector = Stopwatch.GetTimestamp() - stage;
        _dragProfiler.Record(Stopwatch.GetTimestamp() - total, transform, canvas, inspector, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
    private void SceneCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return; _dragging = false; SceneCanvas.ReleaseMouseCapture(); _transformTool.End(); var changed = _dragBefore is not null && _sceneEditor.CommitExternalChange(_dragBefore); _dragBefore = null;
        if (changed) SetDirty(true); RefreshAll(changed ? "Transform updated" : "Object selected"); e.Handled = true;
    }
    private void SceneCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != SceneCanvas || _dragging) return; _selectedId = null; HierarchyList.SelectedItem = null; RefreshCanvas(); RefreshInspector(); StatusText.Text = "Selection cleared";
    }

    private void AddTransformHandles(GameObject item)
    {
        var t = item.Transform; var center = new Vector2(t.Position.X + t.Size.X / 2, t.Position.Y + t.Size.Y / 2);
        var points = new Dictionary<TransformOperation, Vector2>
        {
            [TransformOperation.TopLeft] = Rotate(new(t.Position.X, t.Position.Y), center, t.Rotation),
            [TransformOperation.TopRight] = Rotate(new(t.Position.X + t.Size.X, t.Position.Y), center, t.Rotation),
            [TransformOperation.BottomLeft] = Rotate(new(t.Position.X, t.Position.Y + t.Size.Y), center, t.Rotation),
            [TransformOperation.BottomRight] = Rotate(new(t.Position.X + t.Size.X, t.Position.Y + t.Size.Y), center, t.Rotation),
            [TransformOperation.Rotate] = Rotate(new(center.X, t.Position.Y - 35), center, t.Rotation)
        };
        var top = Rotate(new(center.X, t.Position.Y), center, t.Rotation); var rotation = points[TransformOperation.Rotate];
        SceneCanvas.Children.Add(new Line { X1 = top.X, Y1 = top.Y, X2 = rotation.X, Y2 = rotation.Y, Stroke = Brushes.Gold, StrokeThickness = 2, IsHitTestVisible = false });
        foreach (var (operation, point) in points)
        {
            var cursor = operation switch { TransformOperation.Rotate => Cursors.Hand, TransformOperation.TopRight or TransformOperation.BottomLeft => Cursors.SizeNESW, _ => Cursors.SizeNWSE };
            var handle = new Ellipse { Width = 14, Height = 14, Fill = operation == TransformOperation.Rotate ? Brushes.Orange : Brushes.White, Stroke = Brushes.Gold, StrokeThickness = 2, Tag = operation, Cursor = cursor };
            handle.MouseLeftButtonDown += TransformHandle_MouseDown; Canvas.SetLeft(handle, point.X - 7); Canvas.SetTop(handle, point.Y - 7); SceneCanvas.Children.Add(handle);
        }
    }
    private static Vector2 Rotate(Vector2 point, Vector2 center, float degrees)
    {
        var angle = degrees * MathF.PI / 180; var x = point.X - center.X; var y = point.Y - center.Y;
        return new(center.X + x * MathF.Cos(angle) - y * MathF.Sin(angle), center.Y + x * MathF.Sin(angle) + y * MathF.Cos(angle));
    }

    private void RefreshInspector()
    {
        _updatingInspector = true; var item = Selected; NoSelectionText.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed; InspectorPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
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
        if (e.Key == Key.F3) { _profilingEnabled = !_profilingEnabled; PerformanceOverlay.Visibility = _profilingEnabled ? Visibility.Visible : Visibility.Collapsed; if (_profilingEnabled) _dragProfiler.Reset(); e.Handled = true; return; }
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
    private void Window_Closing(object? sender, CancelEventArgs e) { if (!ConfirmDiscard()) e.Cancel = true; else { _widgetTimer.Stop(); CompositionTarget.Rendering -= CompositionTarget_Rendering; _loaded?.Dispose(); } }
    private void CompositionTarget_Rendering(object? sender, EventArgs e) { if (_profilingEnabled) _dragProfiler.FrameRendered(); }
    private void UpdatePerformanceOverlay()
    {
        if (!_profilingEnabled) return; var value = _dragProfiler.Snapshot();
        PerformanceText.Text = $"EDITOR DRAG PROFILE (F3)\nMouseMove: {value.MouseMoveHz:F1} Hz ({value.MouseMoves})\nHandler: {value.AverageHandlerMs:F3} ms avg / {value.MaxHandlerMs:F3} max\nTransform: {value.AverageTransformMs:F4} ms\nCanvas + selection: {value.AverageCanvasMs:F3} ms\nInspector: {value.AverageInspectorMs:F3} ms\nAlloc: {value.AverageAllocatedBytes:N0} B/event\nGC: {value.Gen0Collections}/{value.Gen1Collections}/{value.Gen2Collections}\nCanvas rebuilds: {value.CanvasRebuilds}\nLayoutUpdated: {value.LayoutUpdates}\nWPF FPS/frame: {value.RenderFps:F1} / {value.AverageFrameIntervalMs:F2} ms\nDirectX Editor loop: none";
    }

    private async Task RunAutomatedDiagnosticsAsync(string outputPath)
    {
        _profilingEnabled = true; var results = new List<object>(); var tempImage = Path.Combine(Path.GetTempPath(), $"mawgli-profile-{Guid.NewGuid():N}.bmp");
        using (var bitmap = new System.Drawing.Bitmap(64, 64)) bitmap.Save(tempImage);
        try
        {
            foreach (var kind in new[] { "Image", "Text", "Clock", "Date" }) foreach (var count in new[] { 1, 3, 10 }) foreach (var mode in new[] { "Burst", "Paced" })
            {
                _project = _archive.CreateProject($"Profile {kind} {count}"); _sceneEditor = new(_project.Scene); _selectedId = null;
                for (var index = 0; index < count; index++)
                {
                    GameObject item = kind switch { "Image" => _sceneEditor.AddImage(_archive.ImportAsset(_project, tempImage), $"Image {index}", new(256, 256)), "Text" => _sceneEditor.AddText(), "Clock" => _sceneEditor.AddClock(), _ => _sceneEditor.AddDate() };
                    item.Transform.Position = new(20 + index * 35, 20 + index * 25); _selectedId = item.Id;
                }
                RefreshAll(); var selected = Selected!; _transformTool.Begin(selected, TransformOperation.Move, Vector2.Zero); _dragProfiler.Reset(); var samples = mode == "Burst" ? 120 : 40;
                for (var sample = 0; sample < samples; sample++) { ProcessTransformMove(new(sample * 3, sample * 2), TransformModifiers.None); if (mode == "Paced") await Dispatcher.Yield(DispatcherPriority.Render); }
                _transformTool.End(); results.Add(new { Kind = kind, ObjectCount = count, Mode = mode, Metrics = _dragProfiler.Snapshot() });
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
    private static string RuntimePath() => Path.Combine(AppContext.BaseDirectory, "MawgliWallpaper.Runtime.exe");
    private sealed record MonitorChoice(string Label, string? DeviceName);
}
