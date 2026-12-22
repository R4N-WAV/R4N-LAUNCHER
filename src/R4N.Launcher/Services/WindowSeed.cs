using System.Runtime.InteropServices;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Services;

/// <summary>Monitor and placement calls for the main window. Sizes are chosen in the logical units of the monitor the
/// window opens on and given to Windows in that monitor's own pixels, so one screen's scale is never applied to another.</summary>
public static class WindowSeed
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int Length, Flags, ShowCmd; public POINT Min, Max; public RECT Normal; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO i);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    private const uint Nearest = 2;

    /// <summary>One monitor: its work area in its own logical units, and what turns them into pixels.</summary>
    public readonly record struct Area(WindowPlacement.Rect Work, double Scale, int OffsetX, int OffsetY);

    /// <summary>The monitor the producer is on (the pointer), where the launcher opens.</summary>
    public static Area? Startup() => GetCursorPos(out var p) ? Read(MonitorFromPoint(p, Nearest)) : null;
    public static Area? Of(IntPtr hwnd) => Read(MonitorFromWindow(hwnd, Nearest));

    private static Area? Read(IntPtr m)
    {
        var i = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (m == IntPtr.Zero || !GetMonitorInfoW(m, ref i)) return null;
        var scale = GetDpiForMonitor(m, 0, out var x, out _) == 0 && x > 0 ? x / 96.0 : 1;
        var w = WindowPlacement.ToLogical(i.Work.L, i.Work.T, i.Work.R, i.Work.B, scale);
        return w.Width < 1 || w.Height < 1 ? null : new Area(w, scale, i.Work.L - i.Monitor.L, i.Work.T - i.Monitor.T);
    }

    /// <summary>What Restore will use, set while the window is still hidden.</summary>
    public static void SetNormal(IntPtr hwnd, Area a, WindowPlacement.Rect r)
    {
        var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref p)) return;
        // placement rectangles are measured from the work area, not from the monitor (a taskbar at the top or left)
        int l = (int)Math.Round(r.Left * a.Scale) - a.OffsetX, t = (int)Math.Round(r.Top * a.Scale) - a.OffsetY;
        p.Normal = new RECT { L = l, T = t, R = l + (int)Math.Round(r.Width * a.Scale), B = t + (int)Math.Round(r.Height * a.Scale) };
        p.ShowCmd = 0;                                   // SW_HIDE: it is not shown yet, and Show decides how
        SetWindowPlacement(hwnd, ref p);
    }

    /// <summary>The size the producer gave a normal window, in logical units; null while it is maximized, minimized or
    /// snapped to an edge (Windows then keeps another size to restore).</summary>
    public static (double Width, double Height)? ChosenSize(IntPtr hwnd)
    {
        var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref p) || p.ShowCmd != 1 || !GetWindowRect(hwnd, out var r) || Of(hwnd) is not { } a) return null;
        int w = r.R - r.L, h = r.B - r.T;
        if (w != p.Normal.R - p.Normal.L || h != p.Normal.B - p.Normal.T) return null;
        return (w / a.Scale, h / a.Scale);
    }
}
