namespace MawgliWallpaper.Editor;

public static class ViewportScaleCalculator
{
    public static double Fit(double sceneWidth, double sceneHeight, double viewportWidth, double viewportHeight)
    {
        if (sceneWidth <= 0 || sceneHeight <= 0 || viewportWidth <= 0 || viewportHeight <= 0) return 1;
        return Math.Min(viewportWidth / sceneWidth, viewportHeight / sceneHeight);
    }

    public static double Actual(double baseFitScale, int zoomPercent) => baseFitScale * zoomPercent / 100d;

    public static (double X, double Y) Pan(double startX, double startY, double pointerStartX, double pointerStartY, double pointerX, double pointerY)
        => (startX + pointerX - pointerStartX, startY + pointerY - pointerStartY);
}
