using System.Collections.Concurrent;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Install;

public sealed record BundleCopy(string Path, bool IsFolder, string? FingerprintVersion, bool OwnedByRecord);

public enum VersionEvidence { None, InstallerRecord, FileFingerprint, RecordAndFingerprint }

/// <summary>What is on this machine for one product, with the evidence.</summary>
public sealed record Detection(
    string ProductId,
    UninstallEntry? Record,
    SemVersion? Version,
    VersionEvidence Evidence,
    CatalogRelease? Build,
    string? BundlePath,
    IReadOnlyList<BundleCopy> Copies,
    IReadOnlyList<string> Notes)
{
    public bool IsInstalled => Record is not null || Copies.Count > 0;
    public bool VersionUnknown => IsInstalled && Version is null;
    public bool HasDuplicates => Copies.Count > 1;
    /// <summary>Installed by the product's own installer (an uninstall record exists): the launcher can update,
    /// repair and remove it through that installer. A bundle without a record is shown but not managed.</summary>
    public bool Manageable => Record is not null && BundlePath is not null;
    public string? Vst3Dir => BundlePath is null ? null : Path.GetDirectoryName(BundlePath);
    public static Detection None(string id) => new(id, null, null, VersionEvidence.None, null, null, [], []);
}

/// <summary>Finds installed copies of catalog products without loading them: the product's uninstall record
/// (by its installer's key), the standard and custom VST3 folders, and file fingerprints (SHA-256 of the
/// plug-in binary compared with every published build). A matching file name alone is never taken as proof.</summary>
public sealed class Detector(IUninstallRegistry registry, IVst3Locations locations)
{
    private readonly ConcurrentDictionary<string, (long Size, DateTime Mtime, string? Sha)> _fingerprints = new(StringComparer.OrdinalIgnoreCase);

    public Detection Detect(CatalogProduct product, CancellationToken ct = default)
    {
        if (product.Releases.Count == 0) return Detection.None(product.ProductId);
        var bundleName = product.Releases[0].Bundle.Name;
        var notes = new List<string>();

        UninstallEntry? record = null;
        foreach (var key in product.Releases.Select(r => r.Installer.UninstallKey).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            record = registry.Find(key);
            if (record is not null) break;
        }

        // candidate bundle locations: the record's install location first (it may be the VST3 folder or the bundle itself)
        var fromRecord = new List<string>();
        if (record?.InstallLocation is { Length: > 0 } loc && IsSafeLocalPath(loc))
        {
            var trimmed = loc.TrimEnd('\\', '/');
            fromRecord.Add(trimmed.EndsWith(bundleName, StringComparison.OrdinalIgnoreCase) ? trimmed : Path.Combine(trimmed, bundleName));
        }
        var fromRoots = locations.AllRoots.Select(r => Path.Combine(r, bundleName));
        var candidates = fromRecord.Concat(fromRoots).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var copies = new List<BundleCopy>();
        foreach (var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var isDir = Directory.Exists(c);
            if (!isDir && !File.Exists(c)) continue;
            if (record is null && isDir && HoldsOnlyUserFiles(product, c)) continue;
            var fp = FingerprintVersion(product, bundleName, c, isDir);
            copies.Add(new BundleCopy(c, isDir, fp, fromRecord.Contains(c, StringComparer.OrdinalIgnoreCase)));
        }

        // the copy the installer owns: its recorded location, else the system folder copy it installs to by default
        string? owned = null;
        if (record is not null)
            owned = copies.FirstOrDefault(c => c.OwnedByRecord)?.Path
                    ?? copies.FirstOrDefault(c => string.Equals(Path.GetDirectoryName(c.Path), Path.GetFullPath(locations.SystemRoot), StringComparison.OrdinalIgnoreCase))?.Path;

        var recordVersion = SemVersion.ParseLoose(record?.DisplayVersion);
        // an installer record written by a release that was published under a renumbered label (see
        // CatalogRelease.PublishedVersion) carries that label; it names the corrected build, unless a release
        // of the product genuinely has that version
        if (recordVersion is not null && product.Releases.All(r => r.SemVer != recordVersion) &&
            product.Releases.Where(r => r.PublishedVersion is { } pv && SemVersion.ParseLoose(pv) == recordVersion).ToList() is [var renamed])
        {
            notes.Add($"Apps & Features shows {recordVersion}, the label {product.DisplayName} {renamed.Version} was published under.");
            recordVersion = renamed.SemVer;
        }
        var ownedCopy = copies.FirstOrDefault(c => c.Path == owned) ?? (record is null ? copies.FirstOrDefault() : null);
        var fpVersion = SemVersion.ParseLoose(ownedCopy?.FingerprintVersion);
        SemVersion? version;
        VersionEvidence evidence;
        if (recordVersion is not null && fpVersion is not null)
        {
            if (recordVersion == fpVersion) { version = recordVersion; evidence = VersionEvidence.RecordAndFingerprint; }
            else
            {
                version = fpVersion; evidence = VersionEvidence.FileFingerprint;
                notes.Add($"Apps & Features says {recordVersion}, but the installed files are {fpVersion}.");
            }
        }
        else if (recordVersion is not null) { version = recordVersion; evidence = VersionEvidence.InstallerRecord; }
        else if (fpVersion is not null) { version = fpVersion; evidence = VersionEvidence.FileFingerprint; }
        else { version = null; evidence = VersionEvidence.None; }

        if (record is not null && owned is null)
            notes.Add($"The installer record exists, but {bundleName} was not found where it was installed.");
        if (record is null && copies.Count > 0)
            notes.Add($"{bundleName} was found without its installer record: it was copied by hand or by another tool. The launcher shows it but does not change it; install from here to manage it.");
        if (copies.Count > 1)
            notes.Add($"{copies.Count} copies of {bundleName} were found; a DAW may load any of them. Remove the ones you don't use.");
        foreach (var c in copies.Where(c => !c.IsFolder))
            notes.Add($"{c.Path} is an old single-file VST3; current builds are folders (bundles).");
        if (ownedCopy is not null && ownedCopy.FingerprintVersion is null && ownedCopy.IsFolder)
            notes.Add("The plug-in binary does not match any published build (modified, damaged, or a build that was never released).");

        var build = version is null ? null : product.Releases.FirstOrDefault(r => r.SemVer == version);
        return new Detection(product.ProductId, record, version, evidence, build, owned ?? ownedCopy?.Path, copies, notes);
    }

    /// <summary>Version of the published build whose plug-in binary has the same SHA-256, if exactly one does.</summary>
    /// <summary>What an uninstaller leaves when the user had put files into the plug-in folder: files, but no plug-in
    /// module and nothing any release of the product ships. No DAW can load it, so it is not an installed copy.</summary>
    public static bool HoldsOnlyUserFiles(CatalogProduct product, string bundlePath)
    {
        try
        {
            var root = Path.GetDirectoryName(bundlePath)!;
            var files = Directory.EnumerateFiles(bundlePath, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToList();
            if (files.Count == 0 || files.Any(f => f.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase))) return false;
            var published = product.Releases.SelectMany(r => r.Files).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return !files.Any(published.Contains);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }   // changing or unreadable: count it
    }

    private string? FingerprintVersion(CatalogProduct product, string bundleName, string path, bool isDir)
    {
        var stem = Path.GetFileNameWithoutExtension(bundleName);
        var binaryRel = $"{bundleName}/Contents/x86_64-win/{stem}.vst3";
        var local = isDir ? Path.Combine(path, "Contents", "x86_64-win", stem + ".vst3") : path;
        var fi = new FileInfo(local);
        if (!fi.Exists) return null;
        var sha = _fingerprints.TryGetValue(local, out var cached) && cached.Size == fi.Length && cached.Mtime == fi.LastWriteTimeUtc
            ? cached.Sha
            : FileVerifier.Sha256OfFile(local);
        _fingerprints[local] = (fi.Length, fi.LastWriteTimeUtc, sha);
        if (sha is null) return null;
        var matches = product.Releases
            .Where(r => r.Files.Any(f => string.Equals(f.Path, binaryRel, StringComparison.OrdinalIgnoreCase) && f.Sha256 == sha))
            .Select(r => r.Version).Distinct().ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static bool IsSafeLocalPath(string p) =>
        Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\", StringComparison.Ordinal) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0;
}
