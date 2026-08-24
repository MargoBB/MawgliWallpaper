using MawgliWallpaper.Graphics;
using MawgliWallpaper.Runtime;

namespace MawgliWallpaper.Tests;

public sealed class RuntimeOptionsTests
{
    [Fact]
    public void NoArguments_DoesNotSelectWallpaperMode() => Assert.Equal(RuntimeMode.None, RuntimeOptions.Parse([]).Mode);

    [Fact]
    public void Wallpaper_RequiresExplicitModeAndParsesOneMonitor()
    {
        var options = RuntimeOptions.Parse(["--wallpaper", "--project", "a.mwp", "--monitor", "1", "--fit"]);
        Assert.Equal(RuntimeMode.Wallpaper, options.Mode); Assert.Equal("1", options.Monitor); Assert.Equal(SceneScalingMode.Fit, options.Scaling);
    }

    [Fact]
    public void SeparateAssignments_ArePreserved()
    {
        var options = RuntimeOptions.Parse(["--wallpaper", "--assignment", "0=A.mwp", "--assignment", "1=B.mwp"]);
        Assert.Equal("A.mwp", options.Assignments["0"]); Assert.Equal("B.mwp", options.Assignments["1"]);
    }

    [Fact]
    public void StartupSettings_AreSafeByDefault()
    {
        var settings = new ApplicationSettings();
        Assert.False(settings.StartApplicationWithWindows); Assert.False(settings.ApplyWallpaperAtStartup);
    }

    [Fact]
    public void ConflictingModes_AreRejected() => Assert.Throws<ArgumentException>(() => RuntimeOptions.Parse(["--windowed", "--wallpaper", "--project", "a.mwp"]));
}
