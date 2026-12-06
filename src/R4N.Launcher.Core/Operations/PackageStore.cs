using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Operations;

public sealed record TransferProgress(long Received, long Total, double BytesPerSecond);

/// <summary>Verified package cache: %LocalAppData%\R4N\Launcher\packages\&lt;product&gt;\&lt;version&gt;\&lt;file&gt;.
/// A file is only kept under its final name after its SHA-256 and size matched the signed catalog.</summary>
public sealed class PackageStore(string root, SafeHttp http, ISystemInfo system, Log? log = null, TimeProvider? clock = null)
{
    public const long DefaultBudget = 512L << 20;
    private readonly Log _log = log ?? Log.Null;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private sealed class PartialInfo { public string? ETag { get; set; } public string? LastModified { get; set; } public string Sha256 { get; set; } = ""; }

    public string PathFor(string productId, string version, string fileName)
    {
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fileName is "." or ".." || productId.Contains("..") || version.Contains(".."))
            throw new ArgumentException("unsafe package name");
        return Path.Combine(root, productId, version, fileName);
    }

    /// <summary>Returns a verified local copy, downloading (or resuming) it if needed.</summary>
    public async Task<string> EnsureAsync(string productId, string version, RemoteFile file, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var final = PathFor(productId, version, file.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(final)!);
        if (File.Exists(final))
        {
            if (new FileInfo(final).Length == file.Size && await Task.Run(() => FileVerifierHash(final), ct).ConfigureAwait(false) == file.Sha256)
            {
                Touch(final);
                return final;
            }
            _log.Warn($"cached {file.Name} did not verify; downloading again");
            File.Delete(final);
        }
        if (system.FreeBytes(root) < file.Size + (64L << 20))
            throw new IOException($"Not enough free disk space to download {file.Name} ({Fmt(file.Size)} needed plus room to spare).");

        var partial = final + ".partial";
        var infoPath = final + ".partial.json";
        PartialInfo? info = null;
        try { if (File.Exists(infoPath)) info = JsonSerializer.Deserialize<PartialInfo>(File.ReadAllText(infoPath)); }
        catch (JsonException) { info = null; }
        long have = File.Exists(partial) && info is not null && info.Sha256 == file.Sha256 ? new FileInfo(partial).Length : 0;
        if (have >= file.Size) have = 0;

        using var resp = await http.GetAsync(file.Url, h =>
        {
            h.Accept.ParseAdd("application/octet-stream");
            if (have > 0 && (info?.ETag ?? info?.LastModified) is { } validator)
            {
                h.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                h.TryAddWithoutValidation("If-Range", validator);
            }
        }, ct).ConfigureAwait(false);

        bool resume = have > 0 && resp.StatusCode == HttpStatusCode.PartialContent &&
                      resp.Content.Headers.ContentRange is { From: { } from, Length: { } len } && from == have && len == file.Size;
        if (!resume) have = 0;
        if (!resp.IsSuccessStatusCode)
            throw new HttpStatusError(resp.StatusCode, SafeHttp.RetryAfter(resp, _clock.GetUtcNow()), $"download of {file.Name} failed (HTTP {(int)resp.StatusCode})");
        var announced = resp.Content.Headers.ContentLength;
        if (announced is { } a && have + a != file.Size)
            throw new InvalidDataException($"{file.Name}: the server offers {Fmt(have + a)}, the catalog says {Fmt(file.Size)}");

        AtomicFile.WriteAllText(infoPath, JsonSerializer.Serialize(new PartialInfo
        {
            ETag = resp.Headers.ETag?.ToString(),
            LastModified = resp.Content.Headers.LastModified?.ToString("R"),
            Sha256 = file.Sha256,
        }));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var output = new FileStream(partial, resume ? FileMode.Open : FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        {
            if (resume)
            {
                // hash what is already there, then append
                var buf0 = new byte[1 << 16];
                int r0;
                output.Position = 0;
                while (output.Position < have && (r0 = await output.ReadAsync(buf0.AsMemory(0, (int)Math.Min(buf0.Length, have - output.Position)), ct).ConfigureAwait(false)) > 0)
                    hash.AppendData(buf0, 0, r0);
                output.SetLength(have);
                output.Position = have;
            }
            await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[1 << 16];          // bounded: memory use does not grow with the package size
            long received = have, lastReport = 0;
            var started = _clock.GetTimestamp();
            int n;
            while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                received += n;
                if (received > file.Size) throw new InvalidDataException($"{file.Name} is larger than the catalog says");
                hash.AppendData(buffer, 0, n);
                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                var now = _clock.GetTimestamp();
                if (progress is not null && (_clock.GetElapsedTime(lastReport, now) >= TimeSpan.FromMilliseconds(125) || received == file.Size))
                {
                    lastReport = now;
                    var secs = Math.Max(0.001, _clock.GetElapsedTime(started, now).TotalSeconds);
                    progress.Report(new TransferProgress(received, file.Size, (received - have) / secs));
                }
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
            if (received != file.Size) throw new IOException($"{file.Name}: the download stopped early ({Fmt(received)} of {Fmt(file.Size)}); it will resume next time");
        }
        var digest = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (digest != file.Sha256)
        {
            File.Delete(partial);
            File.Delete(infoPath);
            throw new InvalidDataException($"{file.Name} does not match the signed catalog (SHA-256 {digest[..12]}…). It was deleted; nothing was installed.");
        }
        File.Move(partial, final, overwrite: true);
        File.Delete(infoPath);
        Touch(final);
        _log.Info($"downloaded and verified {productId} {version} {file.Name}");
        return final;
    }

    /// <summary>Removes least-recently used package versions above the budget. Protected paths (the active job,
    /// installed versions kept for repair) are never removed.</summary>
    public void Evict(long budget, IReadOnlySet<string> protectedFiles)
    {
        if (!Directory.Exists(root)) return;
        var dirs = Directory.EnumerateDirectories(root).SelectMany(Directory.EnumerateDirectories)
            .Select(d => new { Dir = d, Files = Directory.GetFiles(d), Used = LastUsed(d) })
            .OrderBy(x => x.Used).ToList();
        var total = dirs.Sum(d => d.Files.Sum(f => new FileInfo(f).Length));
        foreach (var d in dirs)
        {
            if (total <= budget) break;
            if (d.Files.Any(f => protectedFiles.Contains(Path.GetFullPath(f)))) continue;
            var size = d.Files.Sum(f => new FileInfo(f).Length);
            try { Directory.Delete(d.Dir, recursive: true); total -= size; _log.Info($"evicted cached package {d.Dir}"); }
            catch (IOException) { }
        }
    }

    private static string FileVerifierHash(string path) => Install.FileVerifier.Sha256OfFile(path) ?? "";

    private void Touch(string file) => File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, ".lastused"), _clock.GetUtcNow().ToString("O"));

    private static DateTimeOffset LastUsed(string dir)
    {
        var p = Path.Combine(dir, ".lastused");
        return File.Exists(p) && DateTimeOffset.TryParse(File.ReadAllText(p), out var t) ? t : Directory.GetLastWriteTimeUtc(dir);
    }

    public static string Fmt(long bytes) => bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}
