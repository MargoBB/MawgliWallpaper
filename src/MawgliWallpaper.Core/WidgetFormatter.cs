using System.Globalization;

namespace MawgliWallpaper.Core;

public interface ITimeProvider
{
    DateTime LocalNow { get; }
}

public sealed class SystemTimeProvider : ITimeProvider
{
    public DateTime LocalNow => DateTime.Now;
}

public static class WidgetFormatter
{
    public static bool TryParseAlignment(string? value, out TextAlignment alignment)
    {
        switch (value)
        {
            case "Left": alignment = TextAlignment.Left; return true;
            case "Center": alignment = TextAlignment.Center; return true;
            case "Right": alignment = TextAlignment.Right; return true;
            default: alignment = TextAlignment.Center; return false;
        }
    }

    public static bool TryParseVerticalAlignment(string? value, out VerticalTextAlignment alignment)
    {
        switch (value)
        {
            case "Top": alignment=VerticalTextAlignment.Top; return true;
            case "Center": alignment=VerticalTextAlignment.Center; return true;
            case "Bottom": alignment=VerticalTextAlignment.Bottom; return true;
            default: alignment=VerticalTextAlignment.Center; return false;
        }
    }

    public static string StandardClockFormat(bool use24Hour,bool showSeconds) => use24Hour ? (showSeconds ? "HH:mm:ss" : "HH:mm") : (showSeconds ? "hh:mm:ss tt" : "hh:mm tt");

    public static float HorizontalOffset(float boundsWidth,float contentWidth,TextAlignment alignment) => alignment switch { TextAlignment.Left=>0,TextAlignment.Center=>(boundsWidth-contentWidth)/2,TextAlignment.Right=>boundsWidth-contentWidth,_=>0 };
    public static float VerticalOffset(float boundsHeight,float contentHeight,VerticalTextAlignment alignment) => alignment switch { VerticalTextAlignment.Top=>0,VerticalTextAlignment.Center=>(boundsHeight-contentHeight)/2,VerticalTextAlignment.Bottom=>boundsHeight-contentHeight,_=>0 };

    public static string Clock(ClockComponent component, ITimeProvider time) => Clock(component, time.LocalNow);
    public static string Clock(ClockComponent component, DateTime value)
        => SafeFormat(value, component.Format, "HH:mm", CultureInfo.CurrentCulture);

    public static string Date(DateComponent component, ITimeProvider time) => Date(component, time.LocalNow);
    public static string Date(DateComponent component, DateTime value)
        => SafeFormat(value, component.Format, "d MMMM yyyy", GetCulture(component.Culture));

    public static CultureInfo GetCulture(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return CultureInfo.CurrentCulture;
        try { return CultureInfo.GetCultureInfo(name); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }

    private static string SafeFormat(DateTime value, string? format, string fallback, CultureInfo culture)
    {
        try { return value.ToString(string.IsNullOrWhiteSpace(format) ? fallback : format, culture); }
        catch (FormatException) { return value.ToString(fallback, culture); }
    }
}
