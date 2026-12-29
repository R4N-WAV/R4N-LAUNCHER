namespace R4N.Launcher.Core.Library;

/// <summary>The left edge that the list's heading, tools and rows share, for an available width.</summary>
public readonly record struct ListLayout(double Width, double Start)
{
    public const double HeadingGap = 12, Widest = 1360;

    public static ListLayout For(double w)
    {
        if (!double.IsFinite(w) || w < 0) w = 0;
        var side = w < 600 ? 16 : 28;
        return new ListLayout(w, Math.Max(Math.Min(side, w / 2), Math.Floor((w - Widest) / 2)));
    }
}
