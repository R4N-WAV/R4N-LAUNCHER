using System.Security.Cryptography;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Install;

public sealed record VerifyResult(int Total, IReadOnlyList<string> Missing, IReadOnlyList<string> Damaged, IReadOnlyList<string> Extra)
{
    public bool Ok => Missing.Count == 0 && Damaged.Count == 0;
    public int Problems => Missing.Count + Damaged.Count;
}

/// <summary>Compares the files of an installed bundle with the digests of the build it should be.
/// Read-only: opens files for reading with full sharing, so a DAW that has the plug-in loaded is not disturbed.</summary>
public static class FileVerifier
{
    public static string ToLocal(string vst3Dir, string manifestPath) =>
        Path.Combine(vst3Dir, manifestPath.Replace('/', Path.DirectorySeparatorChar));

    public static Task<VerifyResult> VerifyAsync(CatalogRelease release, string vst3Dir, IProgress<double>? progress = null, CancellationToken ct = default) =>
        Task.Run(() => Verify(release, vst3Dir, progress, ct), ct);

    public static VerifyResult Verify(CatalogRelease release, string vst3Dir, IProgress<double>? progress, CancellationToken ct)
    {
        var missing = new List<string>();
        var damaged = new List<string>();
        long total = Math.Max(1, release.Files.Sum(f => f.Size)), done = 0;
        var buffer = new byte[1 << 20];
        foreach (var f in release.Files)
        {
            ct.ThrowIfCancellationRequested();
            var path = ToLocal(vst3Dir, f.Path);
            var fi = new FileInfo(path);
            if (!fi.Exists) missing.Add(f.Path);
            else if (fi.Length != f.Size) damaged.Add(f.Path);
            else if (!HashMatches(path, f.Sha256, buffer, ct)) damaged.Add(f.Path);
            done += f.Size;
            progress?.Report((double)done / total);
        }
        var listed = new HashSet<string>(release.Files.Select(f => Path.GetFullPath(ToLocal(vst3Dir, f.Path))), StringComparer.OrdinalIgnoreCase);
        var bundle = Path.Combine(vst3Dir, release.Bundle.Name);
        var extra = Directory.Exists(bundle)
            ? Directory.EnumerateFiles(bundle, "*", SearchOption.AllDirectories)
                .Where(p => !listed.Contains(Path.GetFullPath(p)))
                .Select(p => Path.GetRelativePath(vst3Dir, p).Replace(Path.DirectorySeparatorChar, '/')).ToList()
            : [];
        return new VerifyResult(release.Files.Count, missing, damaged, extra);
    }

    public static string? Sha256OfFile(string path, CancellationToken ct = default)
    {
        try
        {
            using var fs = OpenShared(path);
            return Convert.ToHexStringLower(SHA256.HashData(fs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool HashMatches(string path, string expected, byte[] buffer, CancellationToken ct)
    {
        try
        {
            using var fs = OpenShared(path);
            using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int n;
            while ((n = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                h.AppendData(buffer, 0, n);
            }
            return Convert.ToHexStringLower(h.GetHashAndReset()) == expected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
}
