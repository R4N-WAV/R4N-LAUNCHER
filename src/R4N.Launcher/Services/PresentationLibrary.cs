using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Services;

/// <summary>Product pages packaged with the launcher (catalog/presentation: the offline baseline, the same files the
/// catalog publishes) and the media they reference. Every asset is checked against its digest before it is bound:
/// packaged ones once per run, downloaded ones when fetched (cached by digest). Images decode at the size shown.</summary>
public sealed class PresentationLibrary(ImageLoader remote, SafeHttp http, string mediaCache)
{
    private const string Pack = "pack://application:,,,/";
    private readonly Dictionary<string, ProductPresentation?> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _verified = new(StringComparer.Ordinal);

    public ProductPresentation? Packaged(string productId)
    {
        lock (_pages)
        {
            if (_pages.TryGetValue(productId, out var hit)) return hit;
            ProductPresentation? p = null;
            try
            {
                using var s = Application.GetResourceStream(new Uri($"{Pack}Presentation/{productId}.json"))?.Stream;
                if (s is not null) p = PresentationValidator.Parse(s);
            }
            catch (IOException) { }
            return _pages[productId] = p;
        }
    }

    private static string PackUri(PresentationAsset a) => $"{Pack}Presentation/assets/{a.Path}";

    private byte[]? PackagedBytes(PresentationAsset a)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri(PackUri(a)));
            if (info is null) return null;
            using var s = info.Stream;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var bytes = ms.ToArray();
            lock (_verified)
            {
                if (!_verified.TryGetValue(a.Sha256, out var ok))
                    _verified[a.Sha256] = ok = bytes.LongLength == a.Size && Convert.ToHexStringLower(SHA256.HashData(bytes)) == a.Sha256;
                return ok ? bytes : null;
            }
        }
        catch (IOException) { return null; }
    }

    /// <summary>An image asset decoded at <paramref name="decodeWidth"/> physical pixels, or null (missing,
    /// failed digest, offline): the page then shows its quiet placeholder and stays usable.</summary>
    public async Task<ImageSource?> ImageAsync(PresentationAsset? a, int decodeWidth)
    {
        if (a is null || !PresentationValidator.ImageTypes.Contains(a.Type)) return null;
        if (a.IsRemote) return await remote.LoadAsync(new RemoteFile { Url = a.Path, Sha256 = a.Sha256, Size = a.Size }, decodeWidth);
        var bytes = await Task.Run(() => PackagedBytes(a));
        if (bytes is null) return null;
        return await Task.Run(() =>
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return (ImageSource?)bmp;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException) { return null; }
        });
    }

    /// <summary>A local file for an audio asset (fetched only when Play is pressed), verified by digest.</summary>
    public async Task<string?> AudioFileAsync(PresentationAsset a, CancellationToken ct)
    {
        Directory.CreateDirectory(mediaCache);
        var ext = a.Type == "audio/mpeg" ? ".mp3" : ".wav";
        var file = Path.Combine(mediaCache, a.Sha256 + ext);
        if (File.Exists(file) && new FileInfo(file).Length == a.Size) return file;
        byte[]? bytes;
        if (a.IsRemote)
        {
            using var resp = await http.GetAsync(a.Path, null, ct);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentLength > PresentationValidator.MaxAudioBytes) return null;
            bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.LongLength != a.Size || Convert.ToHexStringLower(SHA256.HashData(bytes)) != a.Sha256) return null;
        }
        else bytes = await Task.Run(() => PackagedBytes(a), ct);
        if (bytes is null) return null;
        AtomicFile.WriteAllBytes(file, bytes);
        return file;
    }
}
