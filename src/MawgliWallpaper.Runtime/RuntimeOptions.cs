using MawgliWallpaper.Graphics;

namespace MawgliWallpaper.Runtime;

public enum RuntimeMode { None, Windowed, Wallpaper, Shutdown }
public sealed record RuntimeOptions(RuntimeMode Mode, string? Project, string? Monitor, IReadOnlyDictionary<string, string> Assignments,
    bool Debug, SceneScalingMode Scaling)
{
    public const string Usage = "Use --windowed --project <file.mwp>, --wallpaper --project <file.mwp> [--monitor <index|id>], --wallpaper --assignment <monitor=project>, or --shutdown.";
    public static RuntimeOptions Parse(string[] args)
    {
        var mode = RuntimeMode.None; string? project = null, monitor = null; var debug = false; var scaling = SceneScalingMode.Fill;
        var assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--windowed": SetMode(RuntimeMode.Windowed); break;
                case "--wallpaper": SetMode(RuntimeMode.Wallpaper); break;
                case "--shutdown": SetMode(RuntimeMode.Shutdown); break;
                case "--project" when i + 1 < args.Length: project = args[++i]; break;
                case "--monitor" when i + 1 < args.Length: monitor = args[++i]; break;
                case "--assignment" when i + 1 < args.Length:
                    var value = args[++i]; var separator = value.IndexOf('=');
                    if (separator <= 0 || separator == value.Length - 1) throw new ArgumentException("Assignment must be <monitor=project.mwp>.");
                    assignments[value[..separator]] = value[(separator + 1)..]; break;
                case "--debug": debug = true; break;
                case "--fit": scaling = SceneScalingMode.Fit; break;
                case "--fill": scaling = SceneScalingMode.Fill; break;
                default: throw new ArgumentException($"Unknown or incomplete argument: {args[i]}\n{Usage}");
            }
        }
        if (mode is RuntimeMode.Windowed && string.IsNullOrWhiteSpace(project)) throw new ArgumentException("--windowed requires --project.");
        if (mode is RuntimeMode.Wallpaper && string.IsNullOrWhiteSpace(project) && assignments.Count == 0) throw new ArgumentException("--wallpaper requires --project or --assignment.");
        return new(mode, project, monitor, assignments, debug, scaling);
        void SetMode(RuntimeMode next) { if (mode != RuntimeMode.None && mode != next) throw new ArgumentException("Choose exactly one runtime mode."); mode = next; }
    }
}
