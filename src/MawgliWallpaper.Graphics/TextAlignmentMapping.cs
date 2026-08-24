using MawgliWallpaper.Core;

namespace MawgliWallpaper.Graphics;

public static class TextAlignmentMapping
{
    public static Vortice.DirectWrite.TextAlignment ToDirectWrite(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Left => Vortice.DirectWrite.TextAlignment.Leading,
        TextAlignment.Center => Vortice.DirectWrite.TextAlignment.Center,
        TextAlignment.Right => Vortice.DirectWrite.TextAlignment.Trailing,
        _ => Vortice.DirectWrite.TextAlignment.Center
    };
}
