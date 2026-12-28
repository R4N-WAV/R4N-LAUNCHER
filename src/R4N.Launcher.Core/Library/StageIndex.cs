using System.Text.Json;

namespace R4N.Launcher.Core.Library;

/// <summary>library/stage/index.json: which still and film belong to a plug-in or application, and the dark colour its
/// words stand on. An entry that is not complete is left out, never guessed.</summary>
public sealed class StageIndex
{
    public sealed record Picture(string Still, string StillSha256, int Width, int Height, string? Film, long FilmBytes, string FilmSha256, byte R, byte G, byte B);

    private readonly Dictionary<string, Picture> _pictures = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, Picture> Pictures => _pictures;
    public Picture? For(string id) => _pictures.GetValueOrDefault(id);

    public static StageIndex Parse(string json)
    {
        var x = new StageIndex();
        try
        {
            using var d = JsonDocument.Parse(json);
            foreach (var p in d.RootElement.GetProperty("pictures").EnumerateObject())
            {
                try
                {
                    var v = p.Value;
                    string still = v.GetProperty("still").GetString()!, sha = v.GetProperty("stillSha256").GetString()!;
                    int w = v.GetProperty("width").GetInt32(), h = v.GetProperty("height").GetInt32();
                    var tint = v.GetProperty("tint").EnumerateArray().Select(c => c.GetByte()).ToArray();
                    if (!Plain(still) || sha.Length != 64 || w is < 512 or > 8192 || h is < 320 or > 8192 || tint.Length != 3) continue;
                    var film = v.TryGetProperty("film", out var f) && f.GetString() is { } name && Plain(name) ? name : null;
                    x._pictures[p.Name] = new Picture(still, sha, w, h, film, film is null ? 0 : v.GetProperty("filmBytes").GetInt64(), film is null ? "" : v.GetProperty("filmSha256").GetString() ?? "", tint[0], tint[1], tint[2]);
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException) { }
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return x;
    }

    /// <summary>A file name in the same folder, nothing that could lead out of it.</summary>
    private static bool Plain(string s) => s.Length is > 0 and <= 80 && s[0] != '.' && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');
}

/// <summary>A film: JPEG pictures one after another, played by the launcher itself, so that its colours are the still's own
/// on every PC. "4FLM", then width, height, pictures a second and their number (16 bits each, little endian), then the
/// length of each (32 bits), then the pictures.</summary>
public sealed class StageFilm
{
    public const int MaxFrames = 600;
    private readonly byte[] _data;
    private readonly (int At, int Length)[] _frames;
    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }
    public int Count => _frames.Length;
    public ArraySegment<byte> Frame(int i) => new(_data, _frames[i].At, _frames[i].Length);

    private StageFilm(byte[] data, int w, int h, int fps, (int, int)[] frames) => (_data, Width, Height, Fps, _frames) = (data, w, h, fps, frames);

    /// <summary>Null unless every length fits the file exactly.</summary>
    public static StageFilm? Parse(byte[] b)
    {
        if (b.Length < 12 || b[0] != '4' || b[1] != 'F' || b[2] != 'L' || b[3] != 'M') return null;
        int U16(int at) => b[at] | b[at + 1] << 8;
        int w = U16(4), h = U16(6), fps = U16(8), n = U16(10);
        if (w is < 16 or > 4096 || h is < 16 or > 4096 || fps is < 1 or > 60 || n is < 1 or > MaxFrames || b.Length < 12 + 4 * n) return null;
        var frames = new (int, int)[n];
        long at = 12 + 4 * n;
        for (var i = 0; i < n; i++)
        {
            var len = BitConverter.ToUInt32(b, 12 + 4 * i);
            if (len is 0 || at + len > b.Length) return null;
            frames[i] = ((int)at, (int)len);
            at += len;
        }
        return at == b.Length ? new StageFilm(b, w, h, fps, frames) : null;
    }

    /// <summary>The picture for a moment; the last one stays.</summary>
    public int At(double seconds) => (int)Math.Clamp(Math.Floor(seconds * Fps), 0, Count - 1);
}

/// <summary>Where the names under the picture go: spread over the width while they fit in one line, else in rows.</summary>
public static class StageRow
{
    public readonly record struct Slot(int Row, double X);

    public static IReadOnlyList<Slot> Place(IReadOnlyList<double> widths, double available, double minGap, double maxGap)
    {
        var slots = new Slot[widths.Count];
        if (widths.Count == 0) return slots;
        var sum = widths.Sum();
        if (sum + minGap * (widths.Count - 1) <= available)
        {
            var gap = widths.Count == 1 ? 0 : Math.Min(maxGap, (available - sum) / (widths.Count - 1));
            double x = 0;
            for (var i = 0; i < widths.Count; i++) { slots[i] = new Slot(0, x); x += widths[i] + gap; }
            return slots;
        }
        var row = 0; double at = 0;
        for (var i = 0; i < widths.Count; i++)
        {
            if (at > 0 && at + widths[i] > available) { row++; at = 0; }
            slots[i] = new Slot(row, at);
            at += widths[i] + minGap;
        }
        return slots;
    }

    /// <summary>The next name in a direction, stopping at the ends.</summary>
    public static int Step(int index, int count, int by) => count == 0 ? -1 : Math.Clamp(index + by, 0, count - 1);
}
