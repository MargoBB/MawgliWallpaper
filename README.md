# Mawgli Wallpaper — Stage 1 vertical slice

The solution contains only the first vertical slice: create a scene, import an image into a versioned `.mwp` ZIP archive, save and load the project, and render the scene through Direct3D 11 in a normal application window.

Stage 2 adds an explicitly invoked, reversible WorkerW wallpaper mode. It never changes display, DPI, taskbar, Explorer, personalization, registry, startup, or other Windows settings. Both startup flags default to `false`; no startup mechanism is implemented in this stage.

## Build and test

```powershell
dotnet restore MawgliWallpaper.sln
dotnet build MawgliWallpaper.sln -c Release --no-restore
dotnet test MawgliWallpaper.sln -c Release --no-build --no-restore
```

Run the editor:

```powershell
src/MawgliWallpaper.Editor/bin/Release/net8.0-windows/MawgliWallpaper.Editor.exe
```

Run the DirectX renderer with a saved project in a normal window (does not touch the desktop):

```powershell
src/MawgliWallpaper.Runtime/bin/Release/net8.0-windows/MawgliWallpaper.Runtime.exe --windowed --project C:\path\wallpaper.mwp
```

Wallpaper is applied only with an explicit command or the Editor button:

```powershell
# All monitors
MawgliWallpaper.Runtime.exe --wallpaper --project "C:\Wallpapers\City.mwp"

# One monitor (zero-based index or Screen device name)
MawgliWallpaper.Runtime.exe --wallpaper --monitor 0 --project "C:\Wallpapers\City.mwp"

# Independent projects
MawgliWallpaper.Runtime.exe --wallpaper --assignment "0=C:\Wallpapers\City.mwp" --assignment "1=C:\Wallpapers\Space.mwp"

# Safe even when no Runtime is active
MawgliWallpaper.Runtime.exe --shutdown
```

Use `--fit` or `--fill` (default), and optionally `--debug`. Saved assignments do not cause automatic application. Application-only settings live in `%APPDATA%\MawgliWallpaper\settings.json`.
