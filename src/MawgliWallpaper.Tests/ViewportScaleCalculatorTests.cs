using MawgliWallpaper.Editor;

namespace MawgliWallpaper.Tests;

public sealed class ViewportScaleCalculatorTests
{
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1200)]
    [InlineData(1600, 1200)]
    public void OneHundredPercent_FitsAndPreservesAspectRatio(double sceneWidth, double sceneHeight)
    {
        const double viewportWidth = 1000; const double viewportHeight = 700;
        var fit = ViewportScaleCalculator.Fit(sceneWidth, sceneHeight, viewportWidth, viewportHeight);
        var scaledWidth = sceneWidth * ViewportScaleCalculator.Actual(fit, 100); var scaledHeight = sceneHeight * ViewportScaleCalculator.Actual(fit, 100);

        Assert.True(scaledWidth <= viewportWidth + .001); Assert.True(scaledHeight <= viewportHeight + .001);
        Assert.True(Math.Abs(scaledWidth - viewportWidth) < .001 || Math.Abs(scaledHeight - viewportHeight) < .001);
        Assert.Equal(sceneWidth / sceneHeight, scaledWidth / scaledHeight, 10);
    }

    [Fact]
    public void UserZoom_IsRelativeToBaseFitScale()
    {
        var fit = ViewportScaleCalculator.Fit(1920, 1080, 1000, 700); var at100 = ViewportScaleCalculator.Actual(fit, 100);
        Assert.Equal(at100 * .5, ViewportScaleCalculator.Actual(fit, 50), 10);
        Assert.Equal(at100 * 2, ViewportScaleCalculator.Actual(fit, 200), 10);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(200)]
    public void Pan_UsesScreenPixelDeltaIndependentlyOfZoom(int zoomPercent)
    {
        var fit = ViewportScaleCalculator.Fit(1920, 1080, 1000, 700); _ = ViewportScaleCalculator.Actual(fit, zoomPercent);
        var result = ViewportScaleCalculator.Pan(25, -10, 40, 60, 140, 135);
        Assert.Equal(125, result.X); Assert.Equal(65, result.Y);
    }
}
