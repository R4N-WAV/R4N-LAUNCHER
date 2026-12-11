using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace R4N.Launcher.Core.Prompts;

public sealed record Prompt(Guid Id, string Title, string Body, bool Pinned, DateTimeOffset CreatedUtc, DateTimeOffset EditedUtc, DateTimeOffset? DeletedUtc);

/// <summary>A row for the list: the body is cut to a short preview; the full body is loaded for the editor.</summary>
public sealed record PromptSummary(Guid Id, string Title, string Preview, bool Pinned, DateTimeOffset EditedUtc);

public sealed record ImportReport(int Added, int Skipped, int KeptAsCopies, int Rejected);

/// <summary>The private prompt library: one SQLite file in %LocalAppData%\R4N\Launcher. Prompt text never
/// leaves it except when the producer copies or exports it (no logging, no network).</summary>
public sealed class PromptStore : IDisposable
{
    public const int CurrentSchema = 1;
    public const int MaxTitle = 200, MaxBody = 1_000_000, PreviewLength = 160;
    private readonly SqliteConnection _db;
    private readonly TimeProvider _clock;

    public PromptStore(string file, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=FULL;");
        Exec("PRAGMA foreign_keys=ON;");
        Migrate();
    }

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"));
        if (version > CurrentSchema)
            throw new InvalidOperationException($"The prompt library was created by a newer R4N Launcher (schema {version}). Update the launcher to open it.");
        using var tx = _db.BeginTransaction();
        if (version < 1)
        {
            Exec("""
                CREATE TABLE IF NOT EXISTS prompts (
                  id TEXT PRIMARY KEY NOT NULL,
                  title TEXT NOT NULL,
                  body TEXT NOT NULL,
                  pinned INTEGER NOT NULL DEFAULT 0,
                  createdUtc TEXT NOT NULL,
                  editedUtc TEXT NOT NULL,
                  deletedUtc TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_prompts_order ON prompts (deletedUtc, pinned DESC, editedUtc DESC, id);
                """, tx);
        }
        Exec($"PRAGMA user_version={CurrentSchema};", tx);
        tx.Commit();
    }

    public IReadOnlyList<PromptSummary> List(string? search = null, int limit = 5000)
    {
        using var cmd = _db.CreateCommand();
        var where = "deletedUtc IS NULL";
        if (!string.IsNullOrWhiteSpace(search))
        {
            where += " AND (title LIKE $q ESCAPE '\\' OR body LIKE $q ESCAPE '\\')";
            cmd.Parameters.AddWithValue("$q", "%" + EscapeLike(search.Trim()) + "%");
        }
        cmd.CommandText = $"SELECT id, title, substr(body, 1, {PreviewLength * 2}), pinned, editedUtc FROM prompts WHERE {where} ORDER BY pinned DESC, editedUtc DESC, id LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<PromptSummary>();
        while (r.Read())
            list.Add(new PromptSummary(Guid.Parse(r.GetString(0)), r.GetString(1), Preview(r.GetString(2)), r.GetInt64(3) != 0, ParseTime(r.GetString(4))));
        return list;
    }

    public Prompt? Get(Guid id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id, title, body, pinned, createdUtc, editedUtc, deletedUtc FROM prompts WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    /// <summary>The complete body exactly as saved (for Copy), or null.</summary>
    public string? Body(Guid id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT body FROM prompts WHERE id = $id AND deletedUtc IS NULL";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return cmd.ExecuteScalar() as string;
    }

    public Prompt Create(string title, string body, bool pinned = false)
    {
        Validate(title, body);
        var now = Now();
        var p = new Prompt(Guid.NewGuid(), title, body, pinned, now, now, null);
        Insert(p, null);
        return p;
    }

    /// <summary>Atomic save of title and body (one statement; the edit time moves only if something changed).</summary>
    public Prompt Save(Guid id, string title, string body)
    {
        Validate(title, body);
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE prompts SET title = $t, body = $b, editedUtc = $e WHERE id = $id AND deletedUtc IS NULL AND (title <> $t OR body <> $b)";
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$b", body);
        cmd.Parameters.AddWithValue("$e", Time(Now()));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
        return Get(id) ?? throw new KeyNotFoundException("prompt not found");
    }

    public void SetPinned(Guid id, bool pinned)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE prompts SET pinned = $p WHERE id = $id";
        cmd.Parameters.AddWithValue("$p", pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    public Prompt Duplicate(Guid id)
    {
        var src = Get(id) ?? throw new KeyNotFoundException("prompt not found");
        var title = src.Title.Length + 7 <= MaxTitle ? src.Title + " (copy)" : src.Title;
        return Create(title, src.Body, pinned: false);
    }

    /// <summary>Soft delete: the row stays (with its pin) so Undo restores the same entry.</summary>
    public void Delete(Guid id) => SetDeleted(id, Now());
    public void Undelete(Guid id) => SetDeleted(id, null);

    /// <summary>Removes rows deleted longer ago than <paramref name="age"/> (run at startup).</summary>
    public int PurgeDeleted(TimeSpan age)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM prompts WHERE deletedUtc IS NOT NULL AND deletedUtc < $cut";
        cmd.Parameters.AddWithValue("$cut", Time(Now() - age));
        return cmd.ExecuteNonQuery();
    }

    public int Count() => Convert.ToInt32(Scalar("SELECT count(*) FROM prompts WHERE deletedUtc IS NULL"));

    // ---- versioned import / export -------------------------------------------------------------------------

    public sealed class ExportFile
    {
        public string Format { get; set; } = "r4n-prompts";
        public int Version { get; set; } = 1;
        public DateTimeOffset ExportedUtc { get; set; }
        public List<ExportItem> Prompts { get; set; } = [];
    }

    public sealed class ExportItem
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public bool Pinned { get; set; }
        public DateTimeOffset CreatedUtc { get; set; }
        public DateTimeOffset EditedUtc { get; set; }
    }

    private static readonly JsonSerializerOptions ExportJson = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly JsonSerializerOptions CompactJson = new(ExportJson) { WriteIndented = false };

    public void Export(Stream output) => Export(output, indented: true);

    /// <summary>Compact output (no indentation) is what Send to phone packs into a link.</summary>
    public void Export(Stream output, bool indented)
    {
        var file = new ExportFile { ExportedUtc = Now() };
        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = "SELECT id, title, body, pinned, createdUtc, editedUtc, deletedUtc FROM prompts WHERE deletedUtc IS NULL ORDER BY pinned DESC, editedUtc DESC, id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var p = Read(r);
                file.Prompts.Add(new ExportItem { Id = p.Id, Title = p.Title, Body = p.Body, Pinned = p.Pinned, CreatedUtc = p.CreatedUtc, EditedUtc = p.EditedUtc });
            }
        }
        JsonSerializer.Serialize(output, file, indented ? ExportJson : CompactJson);   // UTF-8, no BOM
    }

    /// <summary>Validates the whole file first, then applies it in one transaction. Identical prompts are skipped;
    /// a prompt with a known id but different content is kept as a separate copy (nothing is overwritten).</summary>
    public ImportReport Import(Stream input)
    {
        ExportFile file;
        try { file = JsonSerializer.Deserialize<ExportFile>(input, ExportJson) ?? throw new InvalidDataException("empty file"); }
        catch (JsonException ex) { throw new InvalidDataException($"This is not an R4N prompt export ({ex.Message})."); }
        if (file.Format != "r4n-prompts") throw new InvalidDataException("This is not an R4N prompt export.");
        if (file.Version is < 1 or > 1) throw new InvalidDataException($"Prompt export version {file.Version} is newer than this launcher understands.");
        if (file.Prompts.Count > 100_000) throw new InvalidDataException("The file holds too many prompts.");
        int added = 0, skipped = 0, copies = 0, rejected = 0;
        var valid = new List<ExportItem>();
        foreach (var it in file.Prompts)
        {
            if (it.Id == Guid.Empty || it.Title is null || it.Body is null || it.Title.Length > MaxTitle || it.Body.Length > MaxBody) { rejected++; continue; }
            valid.Add(it);
        }
        using var tx = _db.BeginTransaction();
        foreach (var it in valid)
        {
            var existing = GetAny(it.Id, tx);
            if (existing is null)
            {
                Insert(new Prompt(it.Id, it.Title, it.Body, it.Pinned, it.CreatedUtc, it.EditedUtc, null), tx);
                added++;
            }
            else if (existing.Title == it.Title && existing.Body == it.Body)
            {
                if (existing.DeletedUtc is not null) { SetDeleted(it.Id, null, tx); added++; } else skipped++;
            }
            else if (DuplicateContentExists(it.Title, it.Body, tx)) skipped++;
            else
            {
                Insert(new Prompt(Guid.NewGuid(), it.Title, it.Body, it.Pinned, it.CreatedUtc, it.EditedUtc, null), tx);
                copies++;
            }
        }
        tx.Commit();
        return new ImportReport(added, skipped, copies, rejected);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private Prompt? GetAny(Guid id, SqliteTransaction tx)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id, title, body, pinned, createdUtc, editedUtc, deletedUtc FROM prompts WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    private bool DuplicateContentExists(string title, string body, SqliteTransaction tx)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM prompts WHERE deletedUtc IS NULL AND title = $t AND body = $b LIMIT 1";
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$b", body);
        return cmd.ExecuteScalar() is not null;
    }

    private void Insert(Prompt p, SqliteTransaction? tx)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO prompts (id, title, body, pinned, createdUtc, editedUtc, deletedUtc) VALUES ($id, $t, $b, $p, $c, $e, $d)";
        cmd.Parameters.AddWithValue("$id", p.Id.ToString());
        cmd.Parameters.AddWithValue("$t", p.Title);
        cmd.Parameters.AddWithValue("$b", p.Body);
        cmd.Parameters.AddWithValue("$p", p.Pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$c", Time(p.CreatedUtc));
        cmd.Parameters.AddWithValue("$e", Time(p.EditedUtc));
        cmd.Parameters.AddWithValue("$d", p.DeletedUtc is { } d ? Time(d) : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private void SetDeleted(Guid id, DateTimeOffset? when, SqliteTransaction? tx = null)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE prompts SET deletedUtc = $d WHERE id = $id";
        cmd.Parameters.AddWithValue("$d", when is { } w ? Time(w) : DBNull.Value);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    private static Prompt Read(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0,
        ParseTime(r.GetString(4)), ParseTime(r.GetString(5)), r.IsDBNull(6) ? null : ParseTime(r.GetString(6)));

    private static void Validate(string title, string body)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        if (title.Length > MaxTitle) throw new ArgumentException($"Titles are limited to {MaxTitle} characters.");
        if (body.Length > MaxBody) throw new ArgumentException("This prompt is too long to save (1,000,000 characters at most).");
    }

    private static string Preview(string body)
    {
        var sb = new StringBuilder(PreviewLength);
        foreach (var ch in body)
        {
            if (sb.Length >= PreviewLength) break;
            sb.Append(char.IsWhiteSpace(ch) ? ' ' : ch);
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), " {2,}", " ").Trim();
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    private DateTimeOffset Now() => _clock.GetUtcNow();
    // fixed-width UTC text sorts chronologically
    private static string Time(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture);
    private static DateTimeOffset ParseTime(string s) => DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);

    private void Exec(string sql, SqliteTransaction? tx = null)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _db.Dispose();
}
