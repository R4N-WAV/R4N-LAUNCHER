namespace R4N.Launcher.Core.Util;

/// <summary>The restored (not maximized) window for a work area, in the target monitor's logical units: clearly smaller
/// than the screen, with at least 16 DIP free on every side.</summary>
public static class WindowPlacement
{
    public const double MinWidth = 720, MinHeight = 540, DesignMaxWidth = 1000, DesignMaxHeight = 680, Edge = 16;

    public readonly record struct Rect(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    private static (double Floor, double Cap) Limits(double length, double min)
    {
        var cap = Math.Max(1, length - 2 * Edge);
        return (Math.Min(min, cap), cap);
    }

    public static (double Width, double Height) Default(double workWidth, double workHeight)
    {
        static double One(double l, double min, double design)
        {
            var (floor, cap) = Limits(l, min);
            return Math.Clamp(Math.Round(0.74 * l, MidpointRounding.AwayFromZero), floor, Math.Max(floor, Math.Min(design, cap)));
        }
        return (One(workWidth, MinWidth, DesignMaxWidth), One(workHeight, MinHeight, DesignMaxHeight));
    }

    /// <summary>The smallest size the window may have on this work area (tiny screens get less than the usual minimum).</summary>
    public static (double Width, double Height) Minimum(double workWidth, double workHeight) =>
        (Limits(workWidth, MinWidth).Floor, Limits(workHeight, MinHeight).Floor);

    /// <summary>A size the producer chose, kept as long as it fits; anything unusable gives the default.</summary>
    public static (double Width, double Height) Restore(double? savedWidth, double? savedHeight, double workWidth, double workHeight)
    {
        if (savedWidth is not { } w || savedHeight is not { } h || !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0) return Default(workWidth, workHeight);
        var (fw, cw) = Limits(workWidth, MinWidth);
        var (fh, ch) = Limits(workHeight, MinHeight);
        return (Math.Clamp(w, fw, cw), Math.Clamp(h, fh, ch));
    }

    public static Rect Centre(Rect work, double width, double height) =>
        new(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);

    /// <summary>Physical pixels of a monitor to its own logical units: one scale for origin and size, so a second
    /// monitor left of the primary one (negative origin) stays where it is.</summary>
    public static Rect ToLogical(double left, double top, double right, double bottom, double scale) =>
        new(left / scale, top / scale, (right - left) / scale, (bottom - top) / scale);
}
