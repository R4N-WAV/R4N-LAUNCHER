namespace R4N.Launcher.Core.Library;

/// <summary>The sphere grid for an available width (data pack 4.2): the same numbers on the desktop and the phone.</summary>
public readonly record struct OrbLayout(double Width, double Gap, int Columns, double Cell)
{
    public const double RowGap = 12, NameBand = 36, HeadingGap = 12, SectionGap = 32;

    public static OrbLayout For(double w)
    {
        if (!double.IsFinite(w) || w < 0) w = 0;
        var small = w < 600;
        double g = small ? 16 : 28, m = small ? 128 : 200;
        var a = Math.Max(0, w - 2 * g);
        var n = (int)Math.Clamp(Math.Floor((a + g) / (m + g)), 1, 6);
        var d = Math.Max(44, Math.Min(264, Math.Floor((a - (n - 1) * g) / n)));
        return new OrbLayout(w, g, n, d);
    }

    public double Diameter => 0.90 * Cell;
    public double Radius => 0.45 * Cell;
    public double Track => Columns * Cell + (Columns - 1) * Gap;
    /// <summary>The left edge of the centred track; headings and incomplete rows start here.</summary>
    public double Start => Math.Max(0, (Width - Track) / 2);
}

/// <summary>A closed, indexed unit sphere whose texture coordinates are the front projection, so the faceplate has no
/// seam (data pack 5.2). One mesh is shared by every model on the page.</summary>
public sealed class SphereMesh
{
    public required float[] Positions { get; init; }   // x, y, z per vertex; also the normals
    public required float[] TexCoords { get; init; }   // u, v per vertex
    public required ushort[] Indices { get; init; }
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Indices.Length / 3;

    public static SphereMesh Create(int n = 48)
    {
        int m = n / 2, verts = (m + 1) * (n + 1);
        var p = new float[verts * 3];
        var uv = new float[verts * 2];
        var idx = new List<ushort>(6 * n * (m - 1));
        for (var j = 0; j <= m; j++)
            for (var i = 0; i <= n; i++)
            {
                double t = Math.PI * j / m, a = 2 * Math.PI * i / n;
                double x = Math.Sin(t) * Math.Cos(a), y = Math.Sin(t) * Math.Sin(a), z = Math.Cos(t);
                var h = j * (n + 1) + i;
                p[3 * h] = (float)x; p[3 * h + 1] = (float)y; p[3 * h + 2] = (float)z;
                uv[2 * h] = (float)(0.5 + 0.5 * x); uv[2 * h + 1] = (float)(0.5 - 0.5 * y);
                if (j < m && i < n)
                {
                    if (j > 0) { idx.Add((ushort)h); idx.Add((ushort)(h + n + 1)); idx.Add((ushort)(h + 1)); }
                    if (j < m - 1) { idx.Add((ushort)(h + 1)); idx.Add((ushort)(h + n + 1)); idx.Add((ushort)(h + n + 2)); }
                }
            }
        return new SphereMesh { Positions = p, TexCoords = uv, Indices = [.. idx] };
    }
}

/// <summary>A value that eases to a target and can be turned around at any moment from where it is.</summary>
public struct Glide(double value)
{
    private double _from = value, _to = value, _start, _duration;

    public static double EaseOut(double u) { u = Math.Clamp(u, 0, 1); return 1 - Math.Pow(1 - u, 3); }
    public static double Settle(double u) { u = Math.Clamp(u, 0, 1); return u * u * (3 - 2 * u); }

    public readonly double Target => _to;
    public readonly double At(double nowMs) => _duration <= 0 ? _to : _from + (_to - _from) * EaseOut((nowMs - _start) / _duration);
    public readonly bool Moving(double nowMs) => _duration > 0 && nowMs - _start < _duration && _from != _to;

    public void To(double target, double nowMs, double durationMs)
    {
        if (target == _to) return;
        _from = At(nowMs);
        _to = target;
        _start = nowMs;
        _duration = durationMs;
    }

    public void Jump(double v) { _from = _to = v; _duration = 0; }
}
