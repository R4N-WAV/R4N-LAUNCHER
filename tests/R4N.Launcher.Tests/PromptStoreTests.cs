using System.Diagnostics;
using System.Text;
using R4N.Launcher.Core.Prompts;

namespace R4N.Launcher.Tests;

public class PromptStoreTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private string Db => Path.Combine(_tmp.Path, "prompts.db");
    private PromptStore Open() => new(Db, _clock);

    private const string Tricky = "Line one\r\n\tindented with a tab\n```csharp\nvar x = \"ü € 🎹 \\n\";\n```\ntrailing spaces   \n\n  ";

    [Fact]
    public void Body_round_trips_exactly_and_survives_reopen()
    {
        Guid id;
        using (var s = Open()) id = s.Create("தமிழ் title — 🎛", Tricky).Id;
        using (var s = Open())
        {
            Assert.Equal(Tricky, s.Body(id));
            Assert.Equal("தமிழ் title — 🎛", s.Get(id)!.Title);
        }
    }

    [Fact]
    public void Order_is_pinned_first_then_edited_desc_then_id()
    {
        using var s = Open();
        var a = s.Create("a", "1");
        _clock.Advance(TimeSpan.FromMinutes(1));
        var b = s.Create("b", "2");
        _clock.Advance(TimeSpan.FromMinutes(1));
        var c = s.Create("c", "3");
        s.SetPinned(a.Id, true);
        Assert.Equal(["a", "c", "b"], s.List().Select(p => p.Title));
        _clock.Advance(TimeSpan.FromMinutes(1));
        s.Save(b.Id, "b", "2 edited");
        Assert.Equal(["a", "b", "c"], s.List().Select(p => p.Title));
    }

    [Fact]
    public void Saving_unchanged_content_keeps_the_edit_time()
    {
        using var s = Open();
        var p = s.Create("t", "body");
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(p.EditedUtc, s.Save(p.Id, "t", "body").EditedUtc);
    }

    [Fact]
    public void Duplicate_gets_a_new_id_and_same_body()
    {
        using var s = Open();
        var p = s.Create("t", Tricky, pinned: true);
        var d = s.Duplicate(p.Id);
        Assert.NotEqual(p.Id, d.Id);
        Assert.Equal(Tricky, d.Body);
        Assert.Equal("t (copy)", d.Title);
        Assert.False(d.Pinned);
    }

    [Fact]
    public void Delete_and_undo_restore_the_same_entry_and_pin()
    {
        using var s = Open();
        var p = s.Create("keep me", "body", pinned: true);
        s.Delete(p.Id);
        Assert.Empty(s.List());
        Assert.Null(s.Body(p.Id));
        s.Undelete(p.Id);
        var back = s.List().Single();
        Assert.Equal(p.Id, back.Id);
        Assert.True(back.Pinned);
    }

    [Fact]
    public void Search_matches_title_and_body_and_treats_wildcards_literally()
    {
        using var s = Open();
        s.Create("Mixing notes", "use 50% wet");
        s.Create("Other", "nothing here");
        s.Create("snake_case", "x");
        Assert.Single(s.List("50%"));
        Assert.Single(s.List("MIXING"));
        Assert.Single(s.List("_case"));
        Assert.Empty(s.List("%%%"));
        Assert.Equal(3, s.List("").Count);
    }

    [Fact]
    public void Export_then_import_into_a_fresh_library_and_conflicts_become_copies()
    {
        var ms = new MemoryStream();
        Guid id;
        using (var s = Open())
        {
            id = s.Create("A", Tricky, pinned: true).Id;
            s.Create("B", "two");
            s.Export(ms);
        }
        var json = Encoding.UTF8.GetString(ms.ToArray());
        Assert.Contains("\"format\": \"r4n-prompts\"", json);
        Assert.False(ms.ToArray().AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));   // UTF-8 without BOM

        using var other = new PromptStore(Path.Combine(_tmp.Path, "other.db"), _clock);
        var r1 = other.Import(new MemoryStream(ms.ToArray()));
        Assert.Equal(new ImportReport(2, 0, 0, 0), r1);
        Assert.Equal(Tricky, other.Body(id));
        Assert.True(other.Get(id)!.Pinned);

        var r2 = other.Import(new MemoryStream(ms.ToArray()));                // identical again: skipped
        Assert.Equal(new ImportReport(0, 2, 0, 0), r2);

        other.Save(id, "A", "changed locally");
        var r3 = other.Import(new MemoryStream(ms.ToArray()));                // same id, different content: kept as a copy
        Assert.Equal(1, r3.KeptAsCopies);
        Assert.Equal("changed locally", other.Body(id));
        Assert.Equal(3, other.Count());
    }

    [Fact]
    public void Invalid_import_changes_nothing()
    {
        using var s = Open();
        s.Create("existing", "x");
        Assert.Throws<InvalidDataException>(() => s.Import(new MemoryStream(Encoding.UTF8.GetBytes("{\"format\":\"something-else\",\"version\":1,\"prompts\":[]}"))));
        Assert.Throws<InvalidDataException>(() => s.Import(new MemoryStream(Encoding.UTF8.GetBytes("{\"format\":\"r4n-prompts\",\"version\":9,\"prompts\":[]}"))));
        Assert.Throws<InvalidDataException>(() => s.Import(new MemoryStream(Encoding.UTF8.GetBytes("not json"))));
        Assert.Equal(1, s.Count());
    }

    [Fact]
    public void Library_from_a_newer_launcher_is_not_opened()
    {
        using (var s = Open()) { }
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=99;";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidOperationException>(Open);
    }

    [Fact]
    public void Preview_is_bounded()
    {
        using var s = Open();
        s.Create("long", new string('x', 50_000));
        Assert.True(s.List().Single().Preview.Length <= PromptStore.PreviewLength);
    }

    /// <summary>Guide target: 1,000 realistic prompts, median save/copy ≤ 100 ms, search ≤ 250 ms. Measured here on
    /// whatever machine runs the tests (the Windows CI run reports its own numbers).</summary>
    [Fact]
    public void Thousand_prompts_perform_within_targets()
    {
        using var s = new PromptStore(Path.Combine(_tmp.Path, "perf.db"));
        var rnd = new Random(1);
        var ids = new List<Guid>();
        for (var i = 0; i < 1000; i++)
            ids.Add(s.Create($"Prompt {i} {(i % 7 == 0 ? "vocal" : "drums")}", string.Join("\n", Enumerable.Range(0, 20 + rnd.Next(60)).Select(l => $"line {l}: compress {i} at {rnd.Next(1, 10)}:1, attack {rnd.Next(1, 30)} ms"))).Id);
        var save = new List<double>(); var copy = new List<double>(); var search = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            var id = ids[rnd.Next(ids.Count)];
            var sw = Stopwatch.StartNew(); s.Save(id, "edited " + i, s.Body(id) + "\nmore"); save.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart(); _ = s.Body(id); copy.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart(); _ = s.List(i % 2 == 0 ? "vocal" : "attack 2"); search.Add(sw.Elapsed.TotalMilliseconds);
        }
        static double Median(List<double> x) => x.Order().ElementAt(x.Count / 2);
        Console.WriteLine($"prompt perf (1000 prompts): save median {Median(save):0.0} ms, copy median {Median(copy):0.00} ms, search median {Median(search):0.0} ms, search max {search.Max():0.0} ms");
        Assert.True(Median(save) <= 100, $"save median {Median(save)} ms");
        Assert.True(Median(copy) <= 100, $"copy median {Median(copy)} ms");
        Assert.True(Median(search) <= 250, $"search median {Median(search)} ms");
    }

    public void Dispose() => _tmp.Dispose();
}

public class ListReconcilerTests
{
    private sealed class Row(int id, string text) { public int Id = id; public string Text = text; }

    private static void Run(List<Row> rows, params (int, string)[] src) =>
        R4N.Launcher.Core.Util.ListReconciler.Reconcile(rows, src, r => r.Id, s => s.Item1, s => new Row(s.Item1, s.Item2), (r, s) => r.Text = s.Item2);

    [Fact]
    public void Surviving_rows_keep_their_object_so_selection_survives_a_save()
    {
        var rows = new List<Row> { new(1, "a"), new(2, "b"), new(3, "c") };
        var selected = rows[1];
        Run(rows, (2, "b edited"), (1, "a"), (3, "c"));      // saving moves the edited prompt to the top
        Assert.Same(selected, rows[0]);
        Assert.Equal("b edited", rows[0].Text);
        Assert.Equal([2, 1, 3], rows.Select(r => r.Id));
    }

    [Fact]
    public void Removes_and_inserts_in_order()
    {
        var rows = new List<Row> { new(1, "a"), new(2, "b") };
        Run(rows, (3, "c"), (1, "a"));
        Assert.Equal([3, 1], rows.Select(r => r.Id));
        Run(rows);
        Assert.Empty(rows);
    }
}

public class ListReconcilerObservableTests
{
    [Fact]
    public void Observable_moves_never_remove_the_selected_row()
    {
        var oc = new System.Collections.ObjectModel.ObservableCollection<string> { "a", "b", "c" };
        var removed = new List<object?>();
        oc.CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove) removed.AddRange(e.OldItems!.Cast<object?>()); };
        R4N.Launcher.Core.Util.ListReconciler.Reconcile(oc, ["c", "a", "b"], x => x, x => x, x => x, (_, _) => { });
        Assert.Equal(["c", "a", "b"], oc);
        Assert.Empty(removed);
    }
}
