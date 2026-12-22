using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Tests;

public class LibraryMapTests
{
    private static readonly LibraryMap Map = LibraryMap.Embedded();
    private static LibraryEntry P(string id, string name, bool installed = false, bool update = false, params string[] text) => new(id, name, Map.SectionOf(id), false, installed, update, text);
    private static LibraryEntry T(LibraryTool t) => new(t.Id, t.Name, t.Section, true, false, false, [t.Purpose]);
    private static readonly LibraryEntry[] All =
    [
        P("r4n.x", "X", true), P("r4n.ringo", "Ringo", true, true, "Rhythm effect"), P("r4n.anbu", "Anbu"), P("r4n.atelier", "Atelier", true), P("r4n.cry", "CRY"),
        P("r4n.kural", "Kural"), P("r4n.mq5", "MQ-5", true), P("r4n.neethi", "Neethi"), P("r4n.isai", "Isai"), P("r4n.thudi", "Thudi"), P("r4n.ih1", "IH1"), P("r4n.ninaivu", "Ninaivu"),
        .. Map.Tools.Select(T),
    ];

    [Fact]
    public void The_packaged_map_is_complete_and_places_all_fifteen_entries()
    {
        Assert.Empty(Map.Problems);
        var p = LibraryProjection.Build(Map, All, "all", "");
        Assert.Empty(p.Problems);
        Assert.Equal(["Mixing", "Instrument", "Effect", "Tools & Applications"], p.Groups.Select(g => g.Title));
        Assert.Equal(["r4n.anbu", "r4n.kural", "r4n.mq5", "r4n.neethi"], p.Groups[0].Ids);
        Assert.Equal(["r4n.isai", "r4n.thudi", "r4n.x"], p.Groups[1].Ids);
        Assert.Equal(["r4n.cry", "r4n.ih1", "r4n.ninaivu", "r4n.ringo"], p.Groups[2].Ids);
        Assert.Equal(["tool.arai", "r4n.atelier", "tool.audio-gallery", "tool.sample"], p.Groups[3].Ids);
    }

    [Fact]
    public void Only_verified_destinations_can_be_opened()
    {
        Assert.Equal("https://r4n-wav.github.io/audio-gallery/", ToolLinks.Resolve(Map, null, "tool.audio-gallery"));
        Assert.Equal("https://r4n-wav.github.io/SAMPLE/", ToolLinks.Resolve(Map, null, "tool.sample"));
        Assert.Null(ToolLinks.Resolve(Map, null, "tool.arai"));
        Assert.Equal("https://arai.example.com/", ToolLinks.Resolve(Map, new Dictionary<string, string> { ["tool.arai"] = "https://arai.example.com/" }, "tool.arai"));
        Assert.Null(ToolLinks.Resolve(Map, new Dictionary<string, string> { ["tool.arai"] = "http://arai.example.com/" }, "tool.arai"));
        Assert.Null(ToolLinks.Resolve(Map, null, "r4n.x"));
    }

    [Theory]
    [InlineData("https://example.com/app/", true)]
    [InlineData("https://example.com/", true)]
    [InlineData("https://example.com", false)]
    [InlineData("http://example.com/", false)]
    [InlineData("https://user:pw@example.com/", false)]
    [InlineData("https://example.com@evil.test/", false)]
    [InlineData("https://example.com:8443/", false)]
    [InlineData("https://example.com/?token=1", false)]
    [InlineData("https://example.com/#x", false)]
    [InlineData("https://example.com/a/../b", false)]
    [InlineData("https://example.com\\evil.test/", false)]
    [InlineData("https://EXAMPLE.com/", false)]
    [InlineData("https://localhost/", false)]
    [InlineData("https://10.0.0.1/", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/x.exe", false)]
    [InlineData("https://example.com/\n", false)]
    [InlineData("", false)]
    public void Addresses_are_plain_https(string url, bool ok) => Assert.Equal(ok, ToolLinks.Check(url) is null);

    [Fact]
    public void Status_comes_first_and_applications_have_none()
    {
        Assert.Equal(["r4n.mq5", "r4n.x", "r4n.ringo", "r4n.atelier"], LibraryProjection.Build(Map, All, "installed", "").Order);
        Assert.Equal(["r4n.ringo"], LibraryProjection.Build(Map, All, "updates", "").Order);
        Assert.Empty(LibraryProjection.Build(Map, All, "installed", "audio gallery").Groups);
    }

    [Theory]
    [InlineData("  RINGO ", "r4n.ringo")]
    [InlineData("rhythm", "r4n.ringo")]
    [InlineData("bounces", "tool.audio-gallery")]
    [InlineData("instrument", "r4n.isai,r4n.thudi,r4n.x,tool.sample")]
    [InlineData("nothing like this", "")]
    public void Search_reads_names_text_sections_and_purposes(string q, string ids) =>
        Assert.Equal(ids, string.Join(',', LibraryProjection.Build(Map, All, "all", q).Order));

    [Fact]
    public void Search_finds_composed_and_decomposed_text_alike()
    {
        var e = P("r4n.x", "Caf\u00e9 X");
        Assert.Single(LibraryProjection.Build(Map, [e], "all", "cafe\u0301").Order);
        Assert.Empty(LibraryProjection.Build(Map, [e], "all", "\ud800").Order);   // a lone surrogate searches, finds nothing
    }

    [Fact]
    public void An_unknown_plugin_stays_visible_and_is_reported()
    {
        var p = LibraryProjection.Build(Map, [.. All, P("r4n.new", "New one"), P("r4n.x", "X again")], "all", "");
        Assert.Equal(("Other plugins", "r4n.new"), (p.Groups[^1].Title, p.Groups[^1].Ids.Single()));
        Assert.Equal(16, p.Count);
        Assert.Equal(2, p.Problems.Count);
    }

    [Theory]
    [InlineData("https://r4n-wav.github.io/SAMPLE/", true)]
    [InlineData("https://r4n-wav.github.io/SAMPLE/?glass=off#x", true)]
    [InlineData("https://r4n-wav.github.io/SAMPLE", false)]
    [InlineData("https://r4n-wav.github.io/SAMPLER/", false)]
    [InlineData("https://r4n-wav.github.io/SAMPLE/../audio-gallery/", false)]
    [InlineData("https://r4n-wav.github.io/audio-gallery/", false)]
    [InlineData("http://r4n-wav.github.io/SAMPLE/", false)]
    [InlineData("https://r4n-wav.github.io:8443/SAMPLE/", false)]
    [InlineData("https://r4n-wav.github.io.example.com/SAMPLE/", false)]
    [InlineData("https://x@r4n-wav.github.io/SAMPLE/", false)]
    [InlineData("file:///C:/SAMPLE/", false)]
    [InlineData("about:blank", false)]
    [InlineData("", false)]
    public void An_application_in_the_side_menu_stays_on_its_own_pages(string to, bool inside) =>
        Assert.Equal(inside, ToolLinks.Inside("https://r4n-wav.github.io/SAMPLE/", to));

    [Fact]
    public void Both_applications_of_the_side_menu_have_a_reviewed_address()
    {
        var map = LibraryMap.Embedded();
        Assert.All(ToolLinks.InSideMenu, id => Assert.NotNull(map.Tool(id)!.Destination));
        Assert.Equal(["tool.audio-gallery", "tool.sample"], ToolLinks.InSideMenu);
    }

    [Fact]
    public void A_broken_map_keeps_every_plugin()
    {
        foreach (var bad in new[] { "", "{", "[]", "null", "{\"schema\":2}", "{\"schema\":1}", "{\"schema\":1,\"tools\":[null],\"groups\":null}" })
        {
            var m = LibraryMap.Parse(bad);
            Assert.Equal(12, LibraryProjection.Build(m, All.Where(e => !e.IsTool).Select(e => e with { Section = m.SectionOf(e.Id) }), "all", "").Count);
        }
        var unsafeMap = LibraryMap.Parse("""
            {"schema":1,"sections":[{"id":"a","title":"A"}],"groups":{"r4n.x":"zz"},"tools":[
            {"id":"tool.a","section":"a","name":"A","gallery":[{"file":"../secret.jpg"}],"destination":"http://a.example/"},{"id":"tool.a","section":"a","name":"A2"},{"id":"x","section":"a","name":"B"}]}
            """);
        Assert.Equal(5, unsafeMap.Problems.Count);
        Assert.Null(Assert.Single(unsafeMap.Tools).Destination);
        Assert.Empty(unsafeMap.Tools[0].Gallery);
    }

    [Fact]
    public void Focus_goes_to_the_next_surviving_neighbour()
    {
        string[] before = ["a", "b", "c", "d"];
        Assert.Equal("b", LibraryProjection.Neighbour(before, ["a", "b"], "b"));
        Assert.Equal("d", LibraryProjection.Neighbour(before, ["a", "d"], "b"));
        Assert.Equal("a", LibraryProjection.Neighbour(before, ["a"], "d"));
        Assert.Null(LibraryProjection.Neighbour(before, [], "b"));
        Assert.Null(LibraryProjection.Neighbour(before, ["a"], "zz"));
    }

    [Fact]
    public void Preferences_survive_damage_and_leave_a_newer_file_alone()
    {
        var dir = Directory.CreateTempSubdirectory("lib-").FullName;
        var f = Path.Combine(dir, "library-view.json");
        var p = LibraryPreferences.Load(f);
        Assert.Equal(("orbs", false, 0), (p.Mode, p.ShowNames, p.Placement));
        p.Mode = "manage"; p.ShowNames = true;
        Assert.True(p.Save(f)); Assert.True(p.Save(f));
        File.WriteAllText(f, "{ broken");
        Assert.Equal("manage", LibraryPreferences.Load(f).Mode);          // the last valid one
        File.WriteAllText(f, "{\"schema\":9,\"mode\":\"future\"}");
        Assert.False(LibraryPreferences.Load(f).Save(f));
        Assert.Contains("future", File.ReadAllText(f));
        Directory.Delete(dir, true);
    }
}

public class OrbGeometryTests
{
    [Theory]   // hand-checked: width, columns, cell
    [InlineData(1600, 6, 234)]
    [InlineData(1216, 5, 209)]
    [InlineData(1920, 6, 264)]
    [InlineData(700, 2, 264)]
    [InlineData(390, 2, 171)]
    [InlineData(320, 2, 136)]
    [InlineData(599, 4, 129)]
    [InlineData(280, 1, 248)]
    public void The_grid_fits_every_width(double w, int columns, double cell)
    {
        var l = OrbLayout.For(w);
        Assert.Equal((columns, cell), (l.Columns, l.Cell));
        Assert.True(l.Track <= w && l.Start >= 0);
    }

    [Fact]
    public void Odd_widths_never_break_the_grid()
    {
        for (var w = 0.0; w < 4000; w += 7.3) { var l = OrbLayout.For(w); Assert.InRange(l.Columns, 1, 6); Assert.InRange(l.Cell, 44, 264); }
        Assert.Equal(44, OrbLayout.For(double.NaN).Cell);
    }

    [Fact]
    public void The_sphere_is_closed_indexed_and_faces_outwards()
    {
        var m = SphereMesh.Create();
        Assert.Equal((25 * 49, 2 * 48 * 23), (m.VertexCount, m.TriangleCount));
        var edges = new Dictionary<(string, string), int>();
        string K(int i) => $"{MathF.Round(m.Positions[3 * i], 4) + 0f},{MathF.Round(m.Positions[3 * i + 1], 4) + 0f},{MathF.Round(m.Positions[3 * i + 2], 4) + 0f}";
        for (var t = 0; t < m.Indices.Length; t += 3)
        {
            var v = Enumerable.Range(0, 3).Select(k => (int)m.Indices[t + k]).ToArray();
            System.Numerics.Vector3 P(int i) => new(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]);
            var n = System.Numerics.Vector3.Cross(P(v[1]) - P(v[0]), P(v[2]) - P(v[0]));
            Assert.True(System.Numerics.Vector3.Dot(n, P(v[0]) + P(v[1]) + P(v[2])) > 0, $"triangle {t / 3} faces inwards");
            for (var k = 0; k < 3; k++) { var e = (K(v[k]), K(v[(k + 1) % 3])); edges[e] = edges.GetValueOrDefault(e) + 1; }
        }
        Assert.All(edges, e => Assert.True(e.Value == 1 && edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) == 1, $"open edge {e.Key}"));
        for (var i = 0; i < m.VertexCount; i++)
        {
            Assert.Equal(0.5 + 0.5 * m.Positions[3 * i], m.TexCoords[2 * i], 5);
            Assert.Equal(0.5 - 0.5 * m.Positions[3 * i + 1], m.TexCoords[2 * i + 1], 5);
        }
    }

    [Fact]
    public void A_glide_turns_round_from_where_it_is()
    {
        var g = new Glide(0);
        g.To(1, 0, 160);
        var mid = g.At(80);
        Assert.Equal(0.875, mid, 6);
        g.To(0, 80, 140);
        Assert.Equal(mid, g.At(80), 6);
        Assert.True(g.At(100) < mid && g.Moving(100));
        Assert.Equal(0, g.At(220), 6);
        Assert.False(g.Moving(220));
    }

    [Fact]
    public void Screens_match_the_python_recipe()
    {
        var src = new byte[300 * 200 * 3];
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 300; x++)
                (src[(y * 300 + x) * 3], src[(y * 300 + x) * 3 + 1], src[(y * 300 + x) * 3 + 2]) = ((byte)(x * 5), (byte)(y * 3 + x), (byte)((x / 20 + y / 20) % 2 == 1 ? 230 : 25));
        using var z = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "data", "library-screens.bin.gz")), CompressionMode.Decompress);
        var golden = new byte[2 * 128 * 128 * 3];
        z.ReadExactly(golden);
        var ours = OrbOptics.Screen(src, 300, 200, 0.7, 0.4, n: 128).Concat(OrbOptics.Screen(src, 300, 200, 0.5, 0.5, inset: true, gain: 1.6, n: 128)).ToArray();
        Assert.Equal(golden.Length, ours.Length);
        Assert.True(golden.Zip(ours, (a, b) => Math.Abs(a - b)).Max() <= 2);
    }

    [Fact]
    public void The_desktop_layers_look_like_the_shader()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "library", "glass");
        var (sw, _, screen) = Png(Path.Combine(dir, "golden-screen.png"));
        var (gw, _, golden) = Png(Path.Combine(dir, "golden.png"));
        var (lw, _, glass) = Png(Path.Combine(dir, "glass.png"));
        Assert.Equal((256, 512), (gw, lw));
        var rgb = new byte[sw * sw * 3];
        for (var i = 0; i < sw * sw; i++) Array.Copy(screen, i * 4, rgb, i * 3, 3);
        var inside = OrbOptics.Refract(rgb, sw, gw, (22, 22, 22));
        double sum = 0, worst = 0; var count = 0;
        for (var y = 0; y < gw; y++)
            for (var x = 0; x < gw; x++)
            {
                var r = Math.Sqrt(Math.Pow((x + 0.5) / 128 - 1, 2) + Math.Pow((y + 0.5) / 128 - 1, 2));
                if (r > 0.97) continue;
                for (var k = 0; k < 3; k++)
                {
                    double a = 0, c = 0;   // the 512 px layer, reduced premultiplied
                    for (var s = 0; s < 4; s++) { var o = ((2 * y + s / 2) * lw + 2 * x + s % 2) * 4; a += glass[o + 3] / 4.0; c += glass[o + k] * glass[o + 3] / 255.0 / 4; }
                    var ours = c + inside[(y * gw + x) * 3 + k] * (1 - a / 255);
                    var at = (y * gw + x) * 4;
                    var theirs = golden[at + k] * golden[at + 3] / 255.0 + 22 * (1 - golden[at + 3] / 255.0);
                    var d = Math.Abs(ours - theirs);
                    sum += d; count++; worst = Math.Max(worst, d);
                }
            }
        // WPF blends in sRGB, the shader in linear light: on this deliberately saturated screen that alone is a few levels
        Assert.True(sum / count < 9 && worst < 70, $"mean difference {sum / count:0.0} of 255, worst {worst:0}");
    }

    internal static (int W, int H, byte[] Rgba) Png(string file)
    {
        var b = File.ReadAllBytes(file);
        int w = 0, h = 0;
        using var idat = new MemoryStream();
        for (var p = 8; p < b.Length;)
        {
            var n = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p));
            var type = Encoding.ASCII.GetString(b, p + 4, 4);
            if (type == "IHDR") (w, h) = (BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p + 8)), BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p + 12)));
            if (type == "IDAT") idat.Write(b, p + 8, n);
            p += n + 12;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var o = new byte[w * h * 4];
        for (var y = 0; y < h; y++) { Assert.Equal(0, z.ReadByte()); z.ReadExactly(o, y * w * 4, w * 4); }
        return (w, h, o);
    }
}

public class WindowPlacementTests
{
    [Theory]   // work area -> compact default
    [InlineData(1920, 1040, 1000, 680)]
    [InlineData(1366, 728, 1000, 540)]
    [InlineData(1280, 680, 947, 540)]
    [InlineData(2560, 1400, 1000, 680)]
    [InlineData(800, 500, 720, 468)]
    [InlineData(700, 400, 668, 368)]
    public void The_restored_window_is_clearly_smaller(double w, double h, double ew, double eh)
    {
        Assert.Equal((ew, eh), WindowPlacement.Default(w, h));
        Assert.True(ew <= w - 32 && eh <= h - 32);
    }

    [Fact]
    public void Saved_sizes_are_kept_when_they_fit()
    {
        Assert.Equal((900, 600), WindowPlacement.Restore(900, 600, 1920, 1040));
        Assert.Equal((1888, 1008), WindowPlacement.Restore(5000, 5000, 1920, 1040));
        Assert.Equal((720, 540), WindowPlacement.Restore(10, 10, 1920, 1040));
        foreach (var bad in new double?[] { null, double.NaN, double.PositiveInfinity, -5, 0 })
            Assert.Equal((1000, 680), WindowPlacement.Restore(bad, 600, 1920, 1040));
    }

    [Fact]
    public void A_monitor_left_of_the_primary_keeps_its_place()
    {
        var m = WindowPlacement.ToLogical(-2880, 0, 0, 1700, 1.5);
        Assert.Equal((-1920, 1920), (m.Left, m.Width));
        var r = WindowPlacement.Centre(m, 1000, 680);
        Assert.True(r.Left >= m.Left + 16 && r.Right <= m.Right - 16);
    }
}
