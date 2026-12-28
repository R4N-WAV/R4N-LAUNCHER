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
        Assert.Equal(["r4n.anbu", "r4n.mq5", "r4n.neethi"], p.Groups[0].Ids);
        Assert.Equal(["r4n.isai", "r4n.thudi", "r4n.x"], p.Groups[1].Ids);
        Assert.Equal(["r4n.cry", "r4n.ih1", "r4n.kural", "r4n.ninaivu", "r4n.ringo"], p.Groups[2].Ids);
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
        p.Mode = "manage"; p.ShowNames = true; p.StageItem = "r4n.kural";
        Assert.True(p.Save(f)); Assert.True(p.Save(f));
        File.WriteAllText(f, "{ broken");
        Assert.Equal(("manage", "r4n.kural"), (LibraryPreferences.Load(f).Mode, LibraryPreferences.Load(f).StageItem));          // the last valid one
        File.WriteAllText(f, "{\"schema\":1,\"mode\":\"orbs\",\"showNames\":true}");                 // as 2.0.0-beta.1 wrote it
        Assert.Equal(("orbs", true, null), (LibraryPreferences.Load(f).Mode, LibraryPreferences.Load(f).ShowNames, LibraryPreferences.Load(f).StageItem));
        File.WriteAllText(f, "{\"schema\":9,\"mode\":\"future\"}");
        Assert.False(LibraryPreferences.Load(f).Save(f));
        Assert.Contains("future", File.ReadAllText(f));
        Directory.Delete(dir, true);
    }
}

public class StageTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "library", "stage");
    private static StageIndex Index => StageIndex.Parse(File.ReadAllText(Path.Combine(Dir, "index.json")));

    [Fact]
    public void Every_plugin_and_application_has_its_picture_and_film()
    {
        var map = LibraryMap.Embedded();
        var ids = map.Groups.Keys.Concat(map.Tools.Select(t => t.Id)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(15, ids.Count);
        Assert.Equal(ids, Index.Pictures.Keys.Order(StringComparer.Ordinal));
        foreach (var (id, p) in Index.Pictures)
        {
            Assert.Equal(p.StillSha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(Dir, p.Still)))));
            var film = File.ReadAllBytes(Path.Combine(Dir, p.Film!));
            Assert.Equal((p.FilmBytes, p.FilmSha256), (film.LongLength, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(film))));
            var f = StageFilm.Parse(film)!;
            Assert.True(f.Count / (double)f.Fps is > 0.8 and < 3.5, $"{id}: {f.Count} pictures at {f.Fps} a second");
            for (var i = 0; i < f.Count; i++) { var j = f.Frame(i); Assert.True(j[0] == 0xFF && j[1] == 0xD8 && j[^2] == 0xFF && j[^1] == 0xD9, $"{id}: picture {i} is no JPEG"); }
            // the words stand on this colour: Text (#F3F2EE) needs at least 7:1 on it
            double L(double r, double g, double b) { double C(double c) { c /= 255; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); } return 0.2126 * C(r) + 0.7152 * C(g) + 0.0722 * C(b); }
            Assert.True((L(0xF3, 0xF2, 0xEE) + 0.05) / (L(p.R, p.G, p.B) + 0.05) >= 7, $"{id}: too light behind the words");
        }
    }

    [Fact]
    public void A_film_is_read_exactly_or_not_at_all()
    {
        byte[] ok = [(byte)'4', (byte)'F', (byte)'L', (byte)'M', 0, 5, 32, 3, 24, 0, 2, 0, 3, 0, 0, 0, 1, 0, 0, 0, 7, 8, 9, 10];
        var f = StageFilm.Parse(ok)!;
        Assert.Equal((1280, 800, 24, 2), (f.Width, f.Height, f.Fps, f.Count));
        Assert.Equal(new byte[] { 7, 8, 9 }, f.Frame(0).ToArray());
        Assert.Equal(new byte[] { 10 }, f.Frame(1).ToArray());
        Assert.Equal((0, 0, 1, 1), (f.At(-1), f.At(0.04), f.At(0.042), f.At(99)));
        for (var n = 0; n < ok.Length; n++) Assert.Null(StageFilm.Parse(ok[..n]));
        Assert.Null(StageFilm.Parse([.. ok, 0]));
        foreach (var (at, v) in new[] { (0, 0), (8, 0), (10, 0), (12, 0), (15, 255), (16, 200) }) { var b = (byte[])ok.Clone(); b[at] = (byte)v; Assert.Null(StageFilm.Parse(b)); }
    }

    [Fact]
    public void Incomplete_or_unsafe_entries_are_left_out()
    {
        foreach (var bad in new[] { "", "{", "[]", "null", "{}", "{\"pictures\":[]}" }) Assert.Empty(StageIndex.Parse(bad).Pictures);
        var sha = new string('a', 64);
        string E(string still, string film = "a.film", string tint = "[1,2,3]") => $$"""{"still":"{{still}}","stillSha256":"{{sha}}","width":1920,"height":1200,"film":"{{film}}","filmBytes":5,"filmSha256":"{{sha}}","tint":{{tint}}}""";
        var x = StageIndex.Parse($$"""{"pictures":{"ok":{{E("a.jpg")}},"up":{{E("../a.jpg")}},"abs":{{E("C:a.jpg")}},"tint":{{E("a.jpg", tint: "[1,2]")}},"big":{{E("a.jpg", tint: "[1,2,300]")}},"film":{{E("a.jpg", "..\\\\a.film")}},"none":{} } }""");
        Assert.Equal(["film", "ok"], x.Pictures.Keys.Order(StringComparer.Ordinal));
        Assert.Null(x.For("film")!.Film);
        Assert.Null(x.For("nobody"));
    }

    [Fact]
    public void The_names_spread_over_one_line_or_wrap_and_never_overlap()
    {
        double[] w = [40, 38, 45, 26, 40, 9, 22, 24, 36, 52, 38, 28, 46, 90, 58];
        for (double a = 60; a < 4000; a += 13)
        {
            var s = StageRow.Place(w, a, 14, 120);
            for (var i = 0; i < w.Length; i++)
            {
                Assert.True(s[i].X >= 0 && (s[i].X + w[i] <= a + 0.001 || s[i].X == 0), $"{a}: {i} leaves the window");
                if (i > 0) Assert.True(s[i].Row == s[i - 1].Row ? s[i].X >= s[i - 1].X + w[i - 1] + 13.99 : s[i].Row == s[i - 1].Row + 1 && s[i].X == 0);
            }
        }
        Assert.Equal(0, StageRow.Place(w, 1208, 14, 120)[^1].Row);         // a 1280 window keeps one line
        Assert.Empty(StageRow.Place([], 100, 14, 120));
        Assert.Equal((-1, 0, 2, 1), (StageRow.Step(0, 0, 1), StageRow.Step(0, 3, -1), StageRow.Step(2, 3, 1), StageRow.Step(0, 3, 1)));
    }

    [Fact]
    public void The_list_keeps_a_margin_at_every_width()
    {
        foreach (var (w, start) in new[] { (390.0, 16.0), (760, 28), (1280, 28), (1920, 280), (0, 0), (double.NaN, 0) }) Assert.Equal(start, ListLayout.For(w).Start);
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
