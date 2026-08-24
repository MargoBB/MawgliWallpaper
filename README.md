# Mawgli Wallpaper — Stage 3B widget system

The solution contains the original vertical slice (scene → image → `.mwp` save/load → Direct3D 11 rendering), the explicitly invoked safe wallpaper Runtime from Stage 2, and the Stage 3A object editor.

Stage 3A treats an image as a scene object that references an imported asset. In the Editor use `Add Object → Image`; each object has its own stable ID, name, transform, size, opacity, z-order, and image component. The hierarchy and canvas support selection, dragging, renaming, deletion, duplication, ordering, undo, and redo. Projects with multiple objects round-trip through the same versioned `.mwp` format used by Runtime.

Stage 3B extends the same component-based scene with `Add Object → Text`, `Clock`, and `Date`. Widgets share Transform, z-order, selection, duplication, undo/redo, serialization, Editor preview, and DirectX Runtime rendering with images. Clock and Date derive their values from local system time at render time; Date supports culture names such as `ru-RU`, `uk-UA`, and `en-US`. The project format remains version 2 and Stage 1/3A projects remain compatible.

Text, Clock, and Date share one `TextStyle` model for font, size, color, alignment, bold, italic, and underline. Styles can be combined and render consistently in Editor and Runtime. Legacy Stage 3B projects with flat text-style fields are migrated during deserialization with Bold/Italic/Underline disabled. The Scene hierarchy supports drag-and-drop reordering with an insertion indicator; it changes only the scene/render Z-order and is recorded as one undoable action—no parenting is created.

Canvas resize preserves aspect ratio by default. `Alt` resizes proportionally from the object center, `Ctrl` freely resizes the selected corner, and `Alt+Ctrl` freely resizes symmetrically around the center; modifiers are evaluated continuously during the gesture. Rotated objects resize in object-local coordinates. Mouse rotation has temporary 45-degree magnetic snap points with an escape threshold, while Inspector rotation remains exact. Each mouse gesture is one undoable action.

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
