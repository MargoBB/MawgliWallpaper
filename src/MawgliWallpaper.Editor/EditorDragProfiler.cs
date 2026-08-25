using System.Diagnostics;

namespace MawgliWallpaper.Editor;

public sealed record DragProfileSnapshot(int MouseMoves, double MouseMoveHz, double AverageHandlerMs, double MaxHandlerMs, double AverageTransformMs, double AverageCanvasMs, double AverageInspectorMs, long AverageAllocatedBytes, int Gen0Collections, int Gen1Collections, int Gen2Collections, int CanvasRebuilds, int VisualsCreated, int BitmapLoads, int LayoutUpdates, double RenderFps, double AverageFrameIntervalMs);

public sealed class EditorDragProfiler
{
    private readonly Stopwatch _period = Stopwatch.StartNew();
    private long _handlerTicks, _maxHandlerTicks, _transformTicks, _canvasTicks, _inspectorTicks, _allocated;
    private int _moves, _canvasRebuilds, _visualsCreated, _bitmapLoads, _layoutUpdates, _renderFrames;
    private int _gen0Start, _gen1Start, _gen2Start;

    public void Reset() { _period.Restart(); _handlerTicks = _maxHandlerTicks = _transformTicks = _canvasTicks = _inspectorTicks = _allocated = 0; _moves = _canvasRebuilds = _visualsCreated = _bitmapLoads = _layoutUpdates = _renderFrames = 0; _gen0Start = GC.CollectionCount(0); _gen1Start = GC.CollectionCount(1); _gen2Start = GC.CollectionCount(2); }
    public void Record(long handler, long transform, long canvas, long inspector, long allocated) { _moves++; _handlerTicks += handler; _maxHandlerTicks = Math.Max(_maxHandlerTicks, handler); _transformTicks += transform; _canvasTicks += canvas; _inspectorTicks += inspector; _allocated += Math.Max(0, allocated); }
    public void CanvasRebuilt() => _canvasRebuilds++;
    public void VisualCreated() => _visualsCreated++;
    public void BitmapLoaded() => _bitmapLoads++;
    public void LayoutUpdated() => _layoutUpdates++;
    public void FrameRendered() => _renderFrames++;
    public DragProfileSnapshot Snapshot()
    {
        var seconds = Math.Max(0.001, _period.Elapsed.TotalSeconds); var count = Math.Max(1, _moves); double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
        return new(_moves, _moves / seconds, Ms(_handlerTicks) / count, Ms(_maxHandlerTicks), Ms(_transformTicks) / count, Ms(_canvasTicks) / count, Ms(_inspectorTicks) / count, _allocated / count, GC.CollectionCount(0) - _gen0Start, GC.CollectionCount(1) - _gen1Start, GC.CollectionCount(2) - _gen2Start, _canvasRebuilds, _visualsCreated, _bitmapLoads, _layoutUpdates, _renderFrames / seconds, _renderFrames == 0 ? 0 : seconds * 1000 / _renderFrames);
    }
}
