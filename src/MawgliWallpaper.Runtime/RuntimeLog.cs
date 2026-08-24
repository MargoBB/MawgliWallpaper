namespace MawgliWallpaper.Runtime;
internal sealed class RuntimeLog : IDisposable
{
    private readonly StreamWriter _writer;
    public RuntimeLog() { var folder = Path.Combine(ApplicationSettings.AppFolder, "logs"); Directory.CreateDirectory(folder); _writer = new(Path.Combine(folder, "runtime.log"), true) { AutoFlush = true }; }
    public void Info(string message) => _writer.WriteLine($"[{DateTimeOffset.Now:O}] [INFO] {message}");
    public void Error(string message, Exception error) => _writer.WriteLine($"[{DateTimeOffset.Now:O}] [ERROR] {message}{Environment.NewLine}{error}");
    public void Dispose() => _writer.Dispose();
}
