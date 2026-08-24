# Mawgli Wallpaper — Stage 1 vertical slice

The solution contains only the first vertical slice: create a scene, import an image into a versioned `.mwp` ZIP archive, save and load the project, and render the scene through Direct3D 11 in a normal application window.

There is no Windows desktop integration, WorkerW host, monitor management, runtime settings, or wallpaper CLI in this stage.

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

Run the DirectX renderer with a saved project in a normal window:

```powershell
src/MawgliWallpaper.Runtime/bin/Release/net8.0-windows/MawgliWallpaper.Runtime.exe C:\path\wallpaper.mwp
```
