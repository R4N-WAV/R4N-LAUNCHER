using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace R4N.Launcher.Core.Catalog;

/// <summary>Identity of what a release puts on disk, independent of how it was packaged (installer compression,
/// wrapping or signing). Scheme r4n-content-v1: relative paths with forward slashes in Unicode form C, rejected
/// if two collide under Windows (case-insensitive) rules, sorted ordinally, then SHA-256 over a length-delimited
/// list of (path, size, file digest). The outer installer and user files are never part of it.
/// Equal identities mean an identical payload. Different identities alone do not prove a newer release changed
/// anything a producer would notice (a version stamp changes bytes): that needs release provenance.</summary>
public static class ContentIdentity
{
    public const string Scheme = "r4n-content-v1";

    public static string Compute(IEnumerable<ManagedFile> files)
    {
        var list = files.Select(f => (Path: f.Path.Replace('\\', '/').Normalize(NormalizationForm.FormC), f.Size, f.Sha256)).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in list)
            if (!seen.Add(f.Path)) throw new InvalidDataException($"two files collide on Windows: {f.Path}");
        list.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(Encoding.ASCII.GetBytes(Scheme + "\n"));
        Span<byte> n = stackalloc byte[8];
        foreach (var f in list)
        {
            var p = Encoding.UTF8.GetBytes(f.Path);
            BinaryPrimitives.WriteInt64LittleEndian(n, p.Length); h.AppendData(n);
            h.AppendData(p);
            BinaryPrimitives.WriteInt64LittleEndian(n, f.Size); h.AppendData(n);
            h.AppendData(Convert.FromHexString(f.Sha256));
        }
        return Scheme + ":" + Convert.ToHexStringLower(h.GetHashAndReset());
    }
}
