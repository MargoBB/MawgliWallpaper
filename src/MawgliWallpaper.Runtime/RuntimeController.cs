using MawgliWallpaper.ProjectSystem;
using MawgliWallpaper.Runtime.Platform.Windows;

namespace MawgliWallpaper.Runtime;

internal sealed class RuntimeController : ApplicationContext, IDisposable
{
    private const string ShutdownEventName = "MawgliWallpaper.Runtime.Shutdown";
    private readonly RuntimeOptions _options; private readonly ApplicationSettings _settings; private readonly RuntimeLog _log; private readonly MonitorManager _monitors = new();
    private readonly IDesktopWallpaperHost _host = new DesktopWallpaperHost(); private readonly Dictionary<string, LoadedProject> _projects = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WallpaperSession> _sessions = []; private readonly System.Windows.Forms.Timer _shutdownTimer = new() { Interval = 200 }; private readonly System.Windows.Forms.Timer _displayTimer = new() { Interval = 400 };
    private EventWaitHandle? _shutdownEvent; private bool _cleaned; private string _monitorSignature = string.Empty;

    public RuntimeController(RuntimeOptions options)
    {
        _options = options; _settings = ApplicationSettings.Load(); _log = new RuntimeLog();
        _shutdownTimer.Tick += (_, _) => { if (_shutdownEvent?.WaitOne(0) == true) ExitThread(); };
        _displayTimer.Tick += (_, _) => { _displayTimer.Stop(); RebuildIfChanged(); };
    }
    public static int RequestShutdown()
    {
        try { using var signal = EventWaitHandle.OpenExisting(ShutdownEventName); signal.Set(); return 0; }
        catch (Exception) { return 0; }
    }
    public int Run()
    {
        try
        {
            _log.Info($"Runtime started. Mode={_options.Mode}");
            if (_options.Mode == RuntimeMode.Windowed) return RunWindowed();
            _shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, ShutdownEventName);
            _host.Initialize(); BuildWallpaperSessions(); _shutdownTimer.Start(); Application.Run(this); return 0;
        }
        catch (Exception error) { _log.Error("Runtime failed", error); MessageBox.Show(error.Message, "Mawgli Wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
        finally { Cleanup(); }
    }
    private int RunWindowed()
    {
        var path = ValidateProject(_options.Project!); using var loaded = new ProjectArchive().Load(path); using var renderer = new MawgliWallpaper.Graphics.DirectX11Renderer(); using var window = new RenderWindow(loaded, renderer);
        _log.Info($"Project loaded: {path}"); Application.Run(window); return 0;
    }
    private void BuildWallpaperSessions()
    {
        var monitors = _monitors.GetMonitors(); _monitorSignature = Signature(monitors); _log.Info($"Monitor detected: {monitors.Count}");
        var targets = ResolveTargets(monitors); if (targets.Count == 0) throw new InvalidOperationException("No requested monitors are currently available.");
        foreach (var (monitor, projectPath) in targets)
        {
            var path = ValidateProject(projectPath); if (!_projects.TryGetValue(path, out var loaded)) { loaded = new ProjectArchive().Load(path); _projects[path] = loaded; _log.Info($"Project loaded: {path}"); }
            var session = new WallpaperSession(loaded, monitor, _settings, _options.Scaling, _options.Debug); session.Window.DisplayConfigurationChanged += OnDisplayChanged; _sessions.Add(session);
            _ = session.Window.Handle; _host.AttachOwnedWindow(session.Window, monitor); session.Start();
            _settings.WallpaperAssignments[monitor.Name] = path; _log.Info($"Wallpaper applied: monitor={monitor.Name}, project={path}, host={_host.HostKind}");
        }
        _settings.Save();
    }
    private List<(MonitorInfo Monitor, string Project)> ResolveTargets(IReadOnlyList<MonitorInfo> monitors)
    {
        var result = new Dictionary<string, (MonitorInfo, string)>(StringComparer.OrdinalIgnoreCase);
        if (_options.Assignments.Count > 0)
        {
            foreach (var assignment in _options.Assignments) { var monitor = monitors.FirstOrDefault(x => x.Id == assignment.Key || x.Name.Equals(assignment.Key, StringComparison.OrdinalIgnoreCase)); if (monitor is not null) result[monitor.Name] = (monitor, assignment.Value); }
        }
        else if (_options.Monitor is not null)
        {
            var monitor = monitors.FirstOrDefault(x => x.Id == _options.Monitor || x.Name.Equals(_options.Monitor, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Monitor not found: {_options.Monitor}"); result[monitor.Name] = (monitor, _options.Project!);
        }
        else foreach (var monitor in monitors) result[monitor.Name] = (monitor, _options.Project!);
        return result.Values.ToList();
    }
    private void OnDisplayChanged(object? sender, EventArgs e) { _displayTimer.Stop(); _displayTimer.Start(); }
    private void RebuildIfChanged()
    {
        try { var current = _monitors.GetMonitors(); if (Signature(current) == _monitorSignature) return; _log.Info("Monitor configuration changed"); DestroySessions(); DisposeProjects(); BuildWallpaperSessions(); }
        catch (Exception error) { _log.Error("Failed to rebuild wallpaper sessions", error); ExitThread(); }
    }
    private void DestroySessions()
    {
        foreach (var session in _sessions.ToArray()) { session.Window.DisplayConfigurationChanged -= OnDisplayChanged; _host.DestroyOwnedWindow(session.Window); session.Dispose(); _log.Info($"Wallpaper disabled: monitor={session.Window.Monitor.Name}"); } _sessions.Clear();
    }
    private void DisposeProjects() { foreach (var project in _projects.Values) project.Dispose(); _projects.Clear(); }
    private static string ValidateProject(string path) { var full = Path.GetFullPath(path); if (!File.Exists(full)) throw new FileNotFoundException("Wallpaper project was not found.", full); return full; }
    private static string Signature(IEnumerable<MonitorInfo> monitors) => string.Join('|', monitors.OrderBy(x => x.Name).Select(x => $"{x.Name}:{x.Bounds}:{x.Dpi}"));
    protected override void ExitThreadCore() { _log.Info("Runtime shutdown"); base.ExitThreadCore(); }
    private void Cleanup() { if (_cleaned) return; _cleaned = true; _shutdownTimer.Stop(); _displayTimer.Stop(); DestroySessions(); DisposeProjects(); _shutdownEvent?.Dispose(); _host.Dispose(); _log.Info("Runtime stopped cleanly"); }
    public new void Dispose() { Cleanup(); _shutdownTimer.Dispose(); _displayTimer.Dispose(); _log.Dispose(); base.Dispose(); }
}
