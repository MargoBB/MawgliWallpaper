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

    public static Vortice.DirectWrite.ParagraphAlignment ToDirectWrite(VerticalTextAlignment alignment) => alignment switch
    {
        VerticalTextAlignment.Top=>Vortice.DirectWrite.ParagraphAlignment.Near,
        VerticalTextAlignment.Center=>Vortice.DirectWrite.ParagraphAlignment.Center,
        VerticalTextAlignment.Bottom=>Vortice.DirectWrite.ParagraphAlignment.Far,
        _=>Vortice.DirectWrite.ParagraphAlignment.Center
    };
}
