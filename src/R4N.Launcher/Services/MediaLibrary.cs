using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace R4N.Launcher.Services;

/// <summary>Opens Explorer on the folder that holds a plug-in, with the plug-in selected.</summary>
public static class ShellFolder
{
    public static void Reveal(string? path)
    {
        if (string.IsNullOrEmpty(path) || !(Directory.Exists(path) || File.Exists(path))) return;
        var full = Path.GetFullPath(path);
        if (SHParseDisplayName(full, IntPtr.Zero, out var pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
        {
            try { if (SHOpenFolderAndSelectItems(pidl, 0, null, 0) == 0) return; }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        var dir = Path.GetDirectoryName(full);
        if (dir is not null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr[]? apidl, uint flags);
}

/// <summary>Motion: short, interruptible (each new animation replaces the running one from its current value)
/// and off when the producer asks for reduced motion or Windows has animations turned off.</summary>
public static class Motion
{
    public static string Setting { get; set; } = "system";
    public static bool Reduced => Setting == "reduced" || (Setting == "system" && !SystemParameters.ClientAreaAnimation);

    public static void Enter(UIElement e, double fromY = 10, int ms = 170)
    {
        if (Reduced) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1; if (e.RenderTransform is TranslateTransform t0) t0.BeginAnimation(TranslateTransform.YProperty, null); return; }
        if (e.RenderTransform is not TranslateTransform t) e.RenderTransform = t = new TranslateTransform();
        var d = new Duration(TimeSpan.FromMilliseconds(ms));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, d) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, d) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>Acceptance hook (R4N_LAUNCHER_FRAMES=&lt;file&gt;): for a UI transition, the latency from the request to
/// the first rendered frame and the frame intervals over the next 600 ms, appended as one JSON line. Off (no
/// cost) unless the variable is set; records timings only, never content.</summary>
public static class FrameProbe
{
    private static readonly string? File = Environment.GetEnvironmentVariable("R4N_LAUNCHER_FRAMES") is { Length: > 0 } f ? f : null;

    public static void Measure(string label)
    {
        if (File is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var stamps = new List<double>();
        double firstAt = -1;
        EventHandler? h = null;
        h = (_, e) =>
        {
            var t = e is RenderingEventArgs r ? r.RenderingTime.TotalMilliseconds : sw.Elapsed.TotalMilliseconds;
            if (stamps.Count == 0 || t > stamps[^1]) stamps.Add(t);
            if (firstAt < 0) firstAt = sw.Elapsed.TotalMilliseconds;
            if (sw.ElapsedMilliseconds < 600) return;
            CompositionTarget.Rendering -= h;
            var first = firstAt;
            var gaps = stamps.Zip(stamps.Skip(1), (a, b) => b - a).OrderBy(x => x).ToList();
            double P(double q) => gaps.Count == 0 ? 0 : gaps[Math.Min(gaps.Count - 1, (int)(q * gaps.Count))];
            var line = System.Text.Json.JsonSerializer.Serialize(new
            {
                label, firstFrameMs = Math.Round(first, 1), frames = stamps.Count, p50Ms = Math.Round(P(0.5), 1), p95Ms = Math.Round(P(0.95), 1),
                maxMs = Math.Round(gaps.Count == 0 ? 0 : gaps[^1], 1), reducedMotion = Motion.Reduced,
            });
            try { System.IO.File.AppendAllText(File, line + Environment.NewLine); } catch (IOException) { }
        };
        CompositionTarget.Rendering += h;
    }
}
