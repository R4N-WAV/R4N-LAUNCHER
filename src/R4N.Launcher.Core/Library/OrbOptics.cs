namespace R4N.Launcher.Core.Library;

/// <summary>The picture work behind a glass ball on the desktop. <see cref="Screen"/> is the crop of library/orbs.py for a
/// product page newer than this build. <see cref="Refract"/> is the screen part of library/glass/orb.frag: what the ball
/// shows of the screen standing inside it. The glass itself (lights, rim, caustic) is the shared layer glass.png, drawn
/// by the same shader; golden images keep all of it equal to the phone.</summary>
public static class OrbOptics
{
    public const double Plane = -0.22, Size = 0.60, Ior = 1.46;
    private static readonly float[] Lin = BuildLinear();
    private static readonly byte[] SrgbTable = BuildSrgb();

    private static float[] BuildLinear()
    {
        var t = new float[256];
        for (var i = 0; i < 256; i++) { var v = i / 255.0; t[i] = (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)); }
        return t;
    }

    private static byte[] BuildSrgb()
    {
        var t = new byte[65536];
        for (var i = 0; i < t.Length; i++) { var v = i / 65535.0; t[i] = (byte)Math.Floor((v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055) * 255 + 0.5); }
        return t;
    }

    private static byte Srgb(double v) => SrgbTable[(int)(Math.Clamp(v, 0, 1) * 65535 + 0.5)];
    private static double Smooth(double a, double b, double x) { var t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>The square screen: <paramref name="rgb"/> is width x height x 3 bytes; the result is n x n x 3.</summary>
    public static byte[] Screen(byte[] rgb, int width, int height, double focalX, double focalY, bool inset = false, double gain = 1, int n = 512, CancellationToken ct = default)
    {
        if (width < 2 || height < 2 || rgb.Length != width * height * 3) throw new ArgumentException("not an RGB image");
        var lin = new float[rgb.Length];
        for (var i = 0; i < rgb.Length; i++) lin[i] = gain == 1 ? Lin[rgb[i]] : (float)Math.Min(1, Lin[rgb[i]] * gain);
        ct.ThrowIfCancellationRequested();
        var a = (double)width / height;
        double sx = Math.Min(1, 1 / a), sy = Math.Min(1, a);
        var fx = Math.Min(Math.Max(focalX, sx / 2), 1 - sx / 2);
        var fy = Math.Min(Math.Max(focalY, sy / 2), 1 - sy / 2);
        var c = inset ? Crop(lin, width, height, 0, 0, width, height, n) : Crop(lin, width, height, (fx - sx / 2) * width, (fy - sy / 2) * height, sx * width, sy * height, n);
        ct.ThrowIfCancellationRequested();
        var o = new byte[n * n * 3];
        if (!inset)
        {
            for (var i = 0; i < o.Length; i++) o[i] = Srgb(c[i]);
            return o;
        }
        var soft = Crop(lin, width, height, 0, 0, width, height, 8);
        var half = 0.88 / a;
        Span<double> s = stackalloc double[3], p = stackalloc double[3];
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                double qx = (x + 0.5) / n * 2 - 1, qy = (y + 0.5) / n * 2 - 1, px = qx / 0.88, py = qy / half;
                Sample(soft, 8, 0.5 + 0.5 * qx, 0.5 + 0.5 * qy, s);
                Sample(c, n, 0.5 + 0.5 * px, 0.5 + 0.5 * py, p);
                var cover = Smooth(0, 0.10, (1 - Math.Abs(px)) * 0.88) * Smooth(0, Math.Min(0.10, half * 0.4), (1 - Math.Abs(py)) * half);
                for (var k = 0; k < 3; k++) o[(y * n + x) * 3 + k] = Srgb(s[k] * 0.6 * (1 - cover) + p[k] * cover);
            }
        return o;
    }

    /// <summary>What the ball shows of a square screen (n x n x 3, sRGB), as an opaque size x size x 3 picture over
    /// <paramref name="canvas"/>. Beyond the silhouette the edge colour continues, so filtering finds no seam.</summary>
    public static byte[] Refract(byte[] screen, int n, int size, (byte R, byte G, byte B) canvas, CancellationToken ct = default)
    {
        if (screen.Length != n * n * 3) throw new ArgumentException("not a square RGB image");
        var levels = Mips(screen, n);
        float[] back = [Lin[canvas.R], Lin[canvas.G], Lin[canvas.B]];
        var o = new byte[size * size * 3];
        Parallel.For(0, size, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, y =>
        {
            Span<double> c = stackalloc double[3], c2 = stackalloc double[3];
            for (var x = 0; x < size; x++)
            {
                double nx = (x + 0.5) / size * 2 - 1, ny = 1 - (y + 0.5) / size * 2;
                var len = Math.Sqrt(nx * nx + ny * ny);
                if (len > 0.9999) { nx *= 0.9999 / len; ny *= 0.9999 / len; len = 0.9999; }
                // Seen straight on, the bent ray stays in the plane through the axis, so only the radius changes.
                var (h, stretch) = Radius(len, size);
                var k = len < 1e-9 ? 0 : h / len;
                double u = 0.5 + 0.5 * nx * k, v = 0.5 - 0.5 * ny * k;
                var lod = Math.Clamp(Math.Max(0, Math.Log2(stretch * n / 2) - 0.35) + 3 * Smooth(0.72, 1.05, h), 0, levels.Count - 1);
                var l0 = (int)lod;
                Sample(levels[l0].Data, levels[l0].N, u, v, c);
                if (lod > l0) { Sample(levels[l0 + 1].Data, levels[l0 + 1].N, u, v, c2); for (var i = 0; i < 3; i++) c[i] += (c2[i] - c[i]) * (lod - l0); }
                var cover = 1 - Smooth(0.86, 1.12, h);
                var shade = (1 - 0.45 * h * h * h) * (0.93 + 0.12 * ny);
                for (var i = 0; i < 3; i++)
                {
                    var p = c[i] * shade;
                    p += p * p * 0.10;
                    p = Math.Min(1, p / (1 + p * 0.10));
                    // blended as the screen blends: in sRGB, over the page
                    o[(y * size + x) * 3 + i] = (byte)Math.Round(Srgb(p) * cover + Srgb(back[i]) * (1 - cover));
                }
            }
        });
        return o;
    }

    /// <summary>Where a ray entering the ball at radius r meets the screen (1 = edge of the screen's square), and how far
    /// apart neighbouring pixels land there.</summary>
    public static (double H, double Stretch) Radius(double r, int size)
    {
        static double At(double r)
        {
            r = Math.Min(r, 0.9999);
            var z = Math.Sqrt(1 - r * r);
            double eta = 1 / Ior, k = eta * z - Math.Sqrt(1 - eta * eta * (1 - z * z));   // refract((0,0,-1), n, eta) = eta*I + k*n
            double dr = k * r, dz = -eta + k * z;
            return (r + dr * ((Plane - z) / dz)) / Size;
        }
        var step = 2.0 / size;
        double h = At(r), across = Math.Abs(At(r) - At(Math.Max(0, r - step))), around = r < 1e-6 ? across : h / r * step;
        return (h, Math.Sqrt(across * across + around * around));
    }

    private static List<(float[] Data, int N)> Mips(byte[] rgb, int n)
    {
        var a = new float[rgb.Length];
        for (var i = 0; i < a.Length; i++) a[i] = Lin[rgb[i]];
        var l = new List<(float[], int)> { (a, n) };
        while (n > 1 && n % 2 == 0)
        {
            var m = n / 2;
            var b = new float[m * m * 3];
            for (var y = 0; y < m; y++)
                for (var x = 0; x < m; x++)
                    for (var k = 0; k < 3; k++)
                        b[(y * m + x) * 3 + k] = (a[(2 * y * n + 2 * x) * 3 + k] + a[(2 * y * n + 2 * x + 1) * 3 + k] + a[((2 * y + 1) * n + 2 * x) * 3 + k] + a[((2 * y + 1) * n + 2 * x + 1) * 3 + k]) / 4;
            l.Add((b, m));
            (a, n) = (b, m);
        }
        return l;
    }

    private static void Sample(float[] img, int n, double u, double v, Span<double> o)
    {
        double x = Math.Clamp(u * n - 0.5, 0, n - 1), y = Math.Clamp(v * n - 0.5, 0, n - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, n - 1), y1 = Math.Min(y0 + 1, n - 1);
        double fx = x - x0, fy = y - y0;
        for (var k = 0; k < 3; k++)
            o[k] = (img[(y0 * n + x0) * 3 + k] * (1 - fx) + img[(y0 * n + x1) * 3 + k] * fx) * (1 - fy) +
                   (img[(y1 * n + x0) * 3 + k] * (1 - fx) + img[(y1 * n + x1) * 3 + k] * fx) * fy;
    }

    private static (int First, float[] W)[] Axis(int src, double start, double length, int n)
    {
        var o = new (int, float[])[n];
        for (var i = 0; i < n; i++)
        {
            double lo = start + length * i / n, hi = start + length * (i + 1) / n;
            if (hi - lo < 1)
            {
                var c = Math.Min(Math.Max((lo + hi) / 2 - 0.5, 0), src - 1);
                var k = (int)Math.Floor(c);
                var f = c - k;
                o[i] = k + 1 < src ? (k, [(float)(1 - f), (float)f]) : (k, [1f]);
                continue;
            }
            int a = Math.Clamp((int)Math.Floor(lo), 0, src - 1), b = Math.Clamp((int)Math.Ceiling(hi), a + 1, src);
            var w = new float[b - a];
            double s = 0;
            for (var k = a; k < b; k++) { var x = Math.Max(0, Math.Min(hi, k + 1) - Math.Max(lo, k)); w[k - a] = (float)x; s += x; }
            for (var k = 0; k < w.Length; k++) w[k] = s > 0 ? (float)(w[k] / s) : 1f / w.Length;
            o[i] = (a, w);
        }
        return o;
    }

    /// <summary>Area-average resampling of a source rectangle to n x n.</summary>
    private static float[] Crop(float[] lin, int w, int h, double x, double y, double cw, double ch, int n)
    {
        var ax = Axis(w, x, cw, n);
        var ay = Axis(h, y, ch, n);
        var mid = new float[n * h * 3];
        for (var j = 0; j < h; j++)
            for (var i = 0; i < n; i++)
            {
                var (first, wt) = ax[i];
                for (var k = 0; k < 3; k++) { float s = 0; for (var q = 0; q < wt.Length; q++) s += wt[q] * lin[(j * w + first + q) * 3 + k]; mid[(j * n + i) * 3 + k] = s; }
            }
        var o = new float[n * n * 3];
        for (var j = 0; j < n; j++)
        {
            var (first, wt) = ay[j];
            for (var q = 0; q < wt.Length; q++)
            {
                int src = (first + q) * n * 3, dst = j * n * 3;
                for (var i = 0; i < n * 3; i++) o[dst + i] += wt[q] * mid[src + i];
            }
        }
        return o;
    }
}
