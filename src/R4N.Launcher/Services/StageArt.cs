using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Services;

/// <summary>The pictures of the Library (library/stage): one full-window still per plug-in and application, and a short
/// film that ends on it. The stills are packaged in the program; the films lie beside it. Everything here is decoration: a missing or unreadable picture leaves the name and the controls.</summary>
public sealed class StageArt(Log log)
{
    private const string Pack = "pack://application:,,,/Library/";
    private readonly Lazy<StageIndex> _index = new(() => StageIndex.Parse(Text("stage/index.json") ?? ""));
    private readonly Lazy<Dictionary<string, string>> _media = new(() =>
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var j = JsonDocument.Parse(Text("art/index.json") ?? "{}");
            if (j.RootElement.TryGetProperty("media", out var m)) foreach (var p in m.EnumerateObject()) d[p.Name] = p.Value.GetProperty("sha256").GetString() ?? "";
        }
        catch (JsonException) { }
        return d;
    });
    // full-window pictures are large (about 9 MB decoded): only the last few are kept
    private const int Keep = 3;
    private readonly LinkedList<(string Key, Task<ImageSource?> Image)> _recent = new();

    public StageIndex.Picture? Picture(string id) => _index.Value.For(id);

    /// <summary>The still, decoded off the UI thread no wider than it is shown.</summary>
    public Task<ImageSource?> StillAsync(string id, int width)
    {
        if (Picture(id) is not { } p) return Task.FromResult<ImageSource?>(null);
        width = Math.Clamp((width + 255) / 256 * 256, 512, p.Width);
        var key = $"{id}@{width}";
        for (var n = _recent.First; n is not null; n = n.Next)
            if (n.Value.Key == key) { _recent.Remove(n); _recent.AddFirst(n); return n.Value.Image; }
        var image = Task.Run(() =>
        {
            try
            {
                var bytes = Bytes("stage/" + p.Still);
                if (bytes is null || Convert.ToHexStringLower(SHA256.HashData(bytes)) != p.StillSha256) { log.Warn($"stage {id}: the packaged picture is missing or damaged"); return null; }
                return (ImageSource?)Decode(bytes, width);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException) { log.Warn($"stage {id}: {ex.Message}"); return null; }
        });
        _recent.AddFirst((key, image));
        while (_recent.Count > Keep) _recent.RemoveLast();
        return image;
    }

    /// <summary>The film beside the program: read and checked off the UI thread; null when it is missing or damaged. It asks
    /// for nothing when there is no entry.</summary>
    public Func<Task<StageFilm?>>? Film(string id) => Picture(id) is not { Film: { } name } p ? null : () => Task.Run(() =>
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Stage", name));
            if (bytes.LongLength == p.FilmBytes && Convert.ToHexStringLower(SHA256.HashData(bytes)) == p.FilmSha256 && StageFilm.Parse(bytes) is { } film) return film;
            log.Warn($"stage {id}: the film is damaged; its picture is shown without it");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Info($"stage {id}: no film ({ex.GetType().Name}); its picture is shown without it"); }
        return null;
    });

    /// <summary>A screenshot of an application page.</summary>
    public Task<ImageSource?> MediaAsync(string file, int decodeWidth) => Task.Run(() =>
    {
        try
        {
            var bytes = Bytes("media/" + file);
            if (bytes is null || !_media.Value.TryGetValue(file, out var sha) || Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha) return null;
            return (ImageSource?)Decode(bytes, decodeWidth);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException) { return null; }
    });

    private static BitmapSource Decode(byte[] bytes, int width)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width > 0) b.DecodePixelWidth = width;
        b.StreamSource = new MemoryStream(bytes);
        b.EndInit();
        b.Freeze();
        return b;
    }

    private static string? Text(string path) => Bytes(path) is { } b ? System.Text.Encoding.UTF8.GetString(b) : null;

    private static byte[]? Bytes(string path)
    {
        try
        {
            using var s = Application.GetResourceStream(new Uri(Pack + path))?.Stream;
            if (s is null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (IOException) { return null; }
    }
}
