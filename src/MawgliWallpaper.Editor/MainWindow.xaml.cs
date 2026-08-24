using System.Windows;
using System.Windows.Media.Imaging;
using MawgliWallpaper.Core;
using MawgliWallpaper.ProjectSystem;
using Microsoft.Win32;

namespace MawgliWallpaper.Editor;

public partial class MainWindow : Window
{
    private readonly ProjectArchive _archive = new();
    private WallpaperProject _project;
    private string? _projectPath;
    private LoadedProject? _loaded;
    public MainWindow() { InitializeComponent(); _project = _archive.CreateProject("Untitled"); RefreshScene(); }
    private void New_Click(object sender, RoutedEventArgs e) { _loaded?.Dispose(); _loaded = null; _projectPath = null; _project = _archive.CreateProject("Untitled"); PreviewImage.Source = null; EmptyText.Visibility = Visibility.Visible; RefreshScene(); StatusText.Text = "New project created."; }
    private void AddImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" }; if (dialog.ShowDialog() != true) return;
        _archive.AddImage(_project, dialog.FileName); PreviewImage.Source = new BitmapImage(new Uri(dialog.FileName)); EmptyText.Visibility = Visibility.Collapsed; RefreshScene(); StatusText.Text = "Image added. Save the project to package the asset.";
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp", DefaultExt = ".mwp", FileName = _project.Name }; if (dialog.ShowDialog() != true) return;
        _archive.Save(_project, dialog.FileName); _projectPath = dialog.FileName; StatusText.Text = $"Saved: {_projectPath}";
    }
    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Mawgli Wallpaper Project|*.mwp" }; if (dialog.ShowDialog() != true) return;
        _loaded?.Dispose(); _loaded = _archive.Load(dialog.FileName); _project = _loaded.Project; _projectPath = dialog.FileName;
        var image = _project.Scene.Objects.SelectMany(x => x.Components).OfType<ImageComponent>().FirstOrDefault(); PreviewImage.Source = image is null ? null : new BitmapImage(new Uri(_loaded.ResolveAsset(image.AssetPath)));
        EmptyText.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed; RefreshScene(); StatusText.Text = $"Loaded: {_projectPath}";
    }
    private void RefreshScene() { ObjectsList.ItemsSource = null; ObjectsList.ItemsSource = _project.Scene.Objects; }
    protected override void OnClosed(EventArgs e) { _loaded?.Dispose(); base.OnClosed(e); }
}
