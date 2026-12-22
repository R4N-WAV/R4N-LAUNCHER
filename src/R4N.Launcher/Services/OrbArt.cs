using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Services;

/// <summary>What the glass balls show. The packaged screen of a product is used when it was made from exactly the
/// screenshot its page names (by digest); a newer page's verified screenshot is prepared here instead. All work is off
/// the UI thread, two pictures at a time.</summary>
public sealed class OrbArt(PresentationLibrary pages, LibraryMap map, Log log)
{
    private const string Pack = "pack://application:,,,/Library/";
    private static readonly (byte, byte, byte) Canvas = (0x16, 0x16, 0x16);
    private readonly SemaphoreSlim _two = new(2, 2);
    private readonly Lazy<OrbIndex> _index = new(() => OrbIndex.Parse(Text("art/index.json") ?? ""));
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

    /// <summary>The glass, and the light under a ball: shared by every ball (library/glass/bake.js).</summary>
    public static ImageSource? Glass { get; } = Layer("glass/glass.png");
    public static ImageSource? Cast { get; } = Layer("glass/cast.png");

    public bool HasScreen(string id, ProductPresentation? page) => map.HeroAsset(id, page) is not null || _index.Value.Orbs.ContainsKey(id);

    /// <summary>Which picture a ball shows; the same key means nothing has to be prepared again.</summary>
    public string Key(string id, ProductPresentation? page) => map.HeroAsset(id, page)?.Sha256 ?? "packaged";

    public async Task<ImageSource?> LoadAsync(string id, ProductPresentation? page, int size)
    {
        await _two.WaitAsync();
        try
        {
            var asset = map.HeroAsset(id, page);
            var ready = _index.Value.For(id, asset?.Sha256);
            if (ready is null && asset is not null)
            {
                var shot = await pages.ImageAsync(asset, Math.Min(asset.Width > 0 ? asset.Width : 1600, 1600));
                if (shot is BitmapSource b)
                {
                    var h = map.Heroes.GetValueOrDefault(id) ?? new OrbHero();
                    return await Task.Run(() =>
                    {
                        var (rgb, w, ht) = Rgb(b);
                        var screen = OrbOptics.Screen(rgb, w, ht, h.Focal is { Length: 2 } f ? f[0] : 0.5, h.Focal is { Length: 2 } g ? g[1] : 0.5, h.Inset, h.Gain);
                        return Bitmap(OrbOptics.Refract(screen, 512, size, Canvas), size);
                    });
                }
                log.Info($"orb {id}: the page's screenshot is not available now; showing the packaged one");
            }
            ready ??= _index.Value.For(id, null) ?? _index.Value.Placeholder;
            return ready?.File(size > 256 ? 512 : 256) is { } file ? await Task.Run(() => FromPackage(file, size)) : null;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            log.Warn($"orb {id}: {ex.Message}");
            return null;
        }
        finally { _two.Release(); }
    }

    private static ImageSource? FromPackage(OrbIndex.TextureFile file, int size)
    {
        var bytes = Bytes("art/" + file.Path);
        if (bytes is null || Convert.ToHexStringLower(SHA256.HashData(bytes)) != file.Sha256) return null;
        var (rgb, w, h) = Rgb(Decode(bytes, 0));
        return w == h ? Bitmap(OrbOptics.Refract(rgb, w, size, Canvas), size) : null;
    }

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

    private static (byte[] Rgb, int W, int H) Rgb(BitmapSource b)
    {
        var c = b.Format == PixelFormats.Rgb24 ? b : new FormatConvertedBitmap(b, PixelFormats.Rgb24, null, 0);
        int w = c.PixelWidth, h = c.PixelHeight, stride = w * 3;
        var o = new byte[stride * h];
        c.CopyPixels(new Int32Rect(0, 0, w, h), o, stride, 0);
        return (o, w, h);
    }

    private static ImageSource Bitmap(byte[] rgb, int n)
    {
        // Bgr32: the format the graphics card takes without another conversion
        var bgr = new byte[n * n * 4];
        for (var i = 0; i < n * n; i++) { bgr[i * 4] = rgb[i * 3 + 2]; bgr[i * 4 + 1] = rgb[i * 3 + 1]; bgr[i * 4 + 2] = rgb[i * 3]; bgr[i * 4 + 3] = 255; }
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgr32, null, bgr, n * 4);
        b.Freeze();
        return b;
    }

    private static ImageSource? Layer(string path)
    {
        try { return Bytes(path) is { } b ? Decode(b, 0) : null; }
        catch (Exception ex) when (ex is IOException or NotSupportedException) { return null; }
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
