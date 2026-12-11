using System.Buffers.Text;
using System.IO.Compression;
using System.Text;

namespace R4N.Launcher.Core.Prompts;

/// <summary>Send to phone / Receive from phone: the whole prompt library as one link to the phone page
/// (web/, GitHub Pages). The prompts travel in the link's fragment (after '#'), which browsers never send to the
/// server, so they are not stored anywhere on the way: only wherever the producer pastes or sends the link.
/// Format: <c>{PhonePage}#/receive/z{base64url(deflate-raw(r4n-prompts v1 JSON))}</c>; a <c>j</c> instead of
/// <c>z</c> carries the JSON uncompressed (phones without CompressionStream). web/app.js reads and writes the same.</summary>
public static class PromptTransfer
{
    public const string PhonePage = "https://r4n-wav.github.io/R4N-LAUNCHER/";
    public const string Marker = "#/receive/";
    /// <summary>The most a QR code holds (version 40, low error correction, byte mode).</summary>
    public const int QrMaxBytes = 2953;
    /// <summary>Above this a link is too long to send reliably through mail or messages: use Export instead.</summary>
    public const int MaxLinkLength = 1_500_000;
    private const int MaxJsonBytes = 64 * 1024 * 1024;

    public static string MakeLink(PromptStore store)
    {
        using var json = new MemoryStream();
        store.Export(json, indented: false);
        using var packed = new MemoryStream();
        using (var z = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true)) json.WriteTo(z);
        return PhonePage + Marker + "z" + Base64Url.EncodeToString(packed.ToArray());
    }

    /// <summary>The prompt export inside a pasted link (or the bare part after the marker, or a pasted export
    /// file's JSON). Throws <see cref="InvalidDataException"/> with a sentence for the producer.</summary>
    public static Stream ReadLink(string text)
    {
        var t = (text ?? "").Trim();
        if (t.StartsWith('{')) return new MemoryStream(Encoding.UTF8.GetBytes(t));
        var at = t.IndexOf(Marker, StringComparison.Ordinal);
        var payload = at >= 0 ? t[(at + Marker.Length)..] : t;
        payload = string.Concat(payload.Where(c => !char.IsWhiteSpace(c)));   // mail apps wrap long links
        if (payload.Length < 2 || payload[0] is not ('z' or 'j'))
            throw new InvalidDataException("This is not a link from Send to desktop. On the phone, open Prompts › ⋯ › Send to desktop and copy the link it makes.");
        byte[] bytes;
        try { bytes = Base64Url.DecodeFromChars(payload.AsSpan(1)); }
        catch (FormatException) { throw new InvalidDataException("The link is incomplete or was changed on the way. Copy the whole link again."); }
        if (payload[0] == 'j') return new MemoryStream(bytes);
        var output = new MemoryStream();
        try
        {
            using var z = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
            var buffer = new byte[81920];
            int n;
            while ((n = z.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + n > MaxJsonBytes) throw new InvalidDataException("The link holds more than a prompt library can.");
                output.Write(buffer, 0, n);
            }
        }
        catch (InvalidDataException ex) when (ex.Message.StartsWith("The link holds", StringComparison.Ordinal)) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new InvalidDataException("The link is incomplete or was changed on the way. Copy the whole link again.");
        }
        output.Position = 0;
        return output;
    }

    /// <summary>A QR code of the link as PNG bytes, or null when the link is too long for one.</summary>
    public static byte[]? QrPng(string link, int pixelsPerModule = 6)
    {
        if (Encoding.UTF8.GetByteCount(link) > QrMaxBytes) return null;
        try
        {
            using var gen = new QRCoder.QRCodeGenerator();
            using var data = gen.CreateQrCode(link, QRCoder.QRCodeGenerator.ECCLevel.L);
            return new QRCoder.PngByteQRCode(data).GetGraphic(pixelsPerModule, drawQuietZones: true);
        }
        catch (QRCoder.Exceptions.DataTooLongException) { return null; }
    }
}
