using System.Security.Cryptography;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Operations;

public enum OpKind { Install, Update, Rollback, Repair, Reinstall, Uninstall }
public enum OpStage { Queued, Downloading, Checking, WaitingForApp, Installing, Verifying, Done, Failed, Cancelled }

public sealed record OpProgress(string ProductId, OpKind Kind, OpStage Stage, double? Fraction, string Message);

public sealed record OpResult(bool Success, OpStage Stage, string Message, VerifyResult? Verification = null,
                              IReadOnlyList<LockingApp>? Lockers = null, string? PreservedFolder = null, int Repaired = 0);

public sealed record OpRequest(CatalogProduct Product, OpKind Kind, CatalogRelease? Target);

/// <summary>Install, update, roll back, repair and remove products through their own installers, one at a time.
/// The launcher process never runs elevated: each installer run gets its own UAC prompt.</summary>
public sealed class OperationEngine(
    PackageStore packages, Detector detector, IInstallerRunner runner, ILockInspector locks, ISystemInfo system,
    ReceiptStore receipts, Journal journal, AppPaths paths, Log log, TimeProvider? clock = null)
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    public static TimeSpan UninstallWait { get; set; } = TimeSpan.FromMinutes(3);
    public bool Busy => _one.CurrentCount == 0;

    public async Task<OpResult> RunAsync(OpRequest req, IProgress<OpProgress> progress, CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
            return new OpResult(false, OpStage.Failed, "Another installation is running. It will finish first.");
        try
        {
            return req.Kind switch
            {
                OpKind.Uninstall => await UninstallAsync(req.Product, progress, ct).ConfigureAwait(false),
                OpKind.Repair => await RepairAsync(req.Product, progress, ct).ConfigureAwait(false),
                _ => await InstallAsync(req.Product, req.Kind, req.Target ?? throw new ArgumentException("no target release"), progress, ct, null).ConfigureAwait(false),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            journal.Clear();
            return new OpResult(false, OpStage.Cancelled, "Cancelled. Nothing was changed.");
        }
        catch (ElevationCancelledException)
        {
            journal.Clear();
            return new OpResult(false, OpStage.Cancelled, "Cancelled at the Windows permission prompt. Nothing was changed.");
        }
        catch (Exception ex)
        {
            log.Error($"{req.Kind} {req.Product.ProductId} failed", ex);
            journal.Clear();
            return new OpResult(false, OpStage.Failed, ex.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Read-only check of an installation against the build it was identified as.</summary>
    public async Task<OpResult> CheckAsync(CatalogProduct product, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        var d = await Task.Run(() => detector.Detect(product, ct), ct).ConfigureAwait(false);
        if (!d.IsInstalled) return new OpResult(false, OpStage.Done, "Not installed.");
        if (d.Build is null || d.Vst3Dir is null)
            return new OpResult(false, OpStage.Done, d.Version is null
                ? "Installed, but the version cannot be identified; nothing to compare the files with."
                : $"Version {d.Version} is not in the catalog; nothing to compare the files with.");
        var v = await FileVerifier.VerifyAsync(d.Build, d.Vst3Dir, Fraction(progress, product, OpKind.Repair, OpStage.Verifying, "Checking files"), ct).ConfigureAwait(false);
        if (v.Ok) TouchReceipt(product, d);
        return new OpResult(v.Ok, OpStage.Done, v.Ok
            ? $"Installation verified: {v.Total} files of {product.DisplayName} {d.Version} match."
            : $"{v.Problems} of {v.Total} files differ from {product.DisplayName} {d.Version} ({v.Missing.Count} missing, {v.Damaged.Count} damaged). Repair restores them.", v);
    }

    private async Task<OpResult> InstallAsync(CatalogProduct product, OpKind kind, CatalogRelease target, IProgress<OpProgress> progress,
                                              CancellationToken ct, VerifyResult? before)
    {
        var adapter = InstallerAdapter.For(target.Installer.Family);
        var detection = detector.Detect(product, ct);
        var opId = Guid.NewGuid().ToString("N")[..12];
        void Step(string step) => journal.Write(new JournalEntry(opId, product.ProductId, product.DisplayName, kind.ToString(),
                                                                 detection.Version?.ToString(), target.Version, step, _clock.GetUtcNow()));
        Step("download");
        Report(progress, product, kind, OpStage.Downloading, 0, $"Downloading {product.DisplayName} {target.Version}");
        // forwarded at once and in order: a report that is posted elsewhere could arrive after the next phase began
        var dl = new OrderedProgress<TransferProgress>(p => Report(progress, product, kind, OpStage.Downloading, (double)p.Received / Math.Max(1, p.Total),
            $"Downloading {PackageStore.Fmt(p.Received)} of {PackageStore.Fmt(p.Total)}"));
        var installer = await packages.EnsureAsync(product.ProductId, target.Version, target.Installer, dl, ct).ConfigureAwait(false);

        // protected staging: keep the verified file open read-only (no writers, no delete/rename) and hash it
        // again through that handle, so the bytes the elevated installer reads are the bytes that were verified
        Report(progress, product, kind, OpStage.Checking, null, "Checking the download");
        await using var held = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(held, ct).ConfigureAwait(false));
        if (digest != target.Installer.Sha256)
            throw new InvalidDataException("The downloaded installer changed after it was verified. Nothing was installed.");

        var bundleFiles = BundleFiles(detection);
        var lockers = locks.FindLockers(bundleFiles);
        if (lockers.Count > 0)
        {
            journal.Clear();
            var names = string.Join(", ", lockers.Select(l => l.Name).Distinct());
            return new OpResult(false, OpStage.WaitingForApp,
                $"{names} is using {product.DisplayName}. Close it (or remove {product.DisplayName} from your project), then press Retry. The download is kept.", Lockers: lockers);
        }
        var need = target.Files.Sum(f => f.Size) * 2;
        var vstDrive = detection.Vst3Dir ?? Path.GetDirectoryName(Path.GetTempPath())!;
        if (system.FreeBytes(vstDrive) < need)
            throw new IOException($"Not enough free disk space for {product.DisplayName} ({PackageStore.Fmt(need)} needed). Nothing was changed.");

        var preserved = PreserveUserFiles(product, detection);

        ct.ThrowIfCancellationRequested();   // last safe point: from here the installer runs to the end
        Step("installer");
        var logFile = Path.Combine(paths.Logs, $"{product.ProductId}-{target.Version}-{opId}.log");
        Report(progress, product, kind, OpStage.Installing, null, $"Installing {product.DisplayName} {target.Version} (Windows asks for permission)");
        var code = await runner.RunElevatedAsync(installer, adapter.InstallArguments(logFile), CancellationToken.None).ConfigureAwait(false);
        log.Info($"{kind} {product.ProductId} {target.Version}: installer exit {code}");
        var outcome = adapter.Interpret(code);
        if (outcome != InstallerOutcome.Success)
        {
            journal.Clear();
            var after = detector.Detect(product, CancellationToken.None);
            var state = after.Version is null ? "not installed" : $"{product.DisplayName} {after.Version} is installed";
            var lockersNow = outcome == InstallerOutcome.InUse ? locks.FindLockers(BundleFiles(after)) : [];
            return new OpResult(false, outcome == InstallerOutcome.InUse ? OpStage.WaitingForApp : OpStage.Failed,
                $"{Capital(adapter.Describe(code))}. Current state: {state}." +
                (outcome == InstallerOutcome.InUse ? " Close the app that has it loaded, then press Retry." : ""), Lockers: lockersNow, PreservedFolder: preserved);
        }

        // a zero exit code is not proof: check the record, the version and every file
        Step("verify");
        Report(progress, product, kind, OpStage.Verifying, 0, "Verifying the installation");
        var result = detector.Detect(product, CancellationToken.None);
        if (!result.Manageable || result.Vst3Dir is null)
            return Done(false, OpStage.Failed, $"The installer finished, but {product.Releases[0].Bundle.Name} was not found where it should be.", null, preserved);
        if (result.Version != target.SemVer)
            return Done(false, OpStage.Failed, $"The installer finished, but {product.DisplayName} {result.Version?.ToString() ?? "(unknown version)"} is installed instead of {target.Version}.", null, preserved);
        var check = await FileVerifier.VerifyAsync(target, result.Vst3Dir, Fraction(progress, product, kind, OpStage.Verifying, "Verifying the installation"), CancellationToken.None).ConfigureAwait(false);
        if (!check.Ok)
            return Done(false, OpStage.Failed, $"Installed, but {check.Problems} of {check.Total} files do not match {target.Version}. Try Repair.", check, preserved);

        receipts.Save(new Receipt(product.ProductId, target.Version, target.BuildId, target.Installer.Sha256, target.Installer.Family,
            target.Installer.UninstallKey, result.BundlePath!, target.ManifestSha256, kind.ToString(), _clock.GetUtcNow(), _clock.GetUtcNow()));
        var msg = kind switch
        {
            OpKind.Update => $"Updated to {product.DisplayName} {target.Version}. Rescan plug-ins in your DAW if it does not pick it up.",
            OpKind.Rollback => $"{product.DisplayName} {target.Version} is installed again (rolled back).",
            OpKind.Repair => $"Repaired: {before?.Problems ?? 0} file(s) restored. All {check.Total} files of {target.Version} verified.",
            OpKind.Reinstall => $"{product.DisplayName} {target.Version} reinstalled and verified.",
            _ => $"{product.DisplayName} {target.Version} is installed and verified. Rescan plug-ins in your DAW.",
        };
        if (preserved is not null) msg += $" Files you had added inside the plug-in folder were saved to {preserved}.";
        return Done(true, OpStage.Done, msg, check, preserved, before?.Problems ?? 0);
    }

    private async Task<OpResult> RepairAsync(CatalogProduct product, IProgress<OpProgress> progress, CancellationToken ct)
    {
        var d = detector.Detect(product, ct);
        if (!d.Manageable)
            return new OpResult(false, OpStage.Failed, d.IsInstalled
                ? $"{product.DisplayName} was not installed by its installer, so it cannot be repaired in place. Install it from here to manage it."
                : $"{product.DisplayName} is not installed.");
        if (d.Build is null)
            return new OpResult(false, OpStage.Failed, d.Version is null
                ? $"The installed version of {product.DisplayName} cannot be identified, so there is no exact build to restore. Use Reinstall to put a known version in place."
                : $"{product.DisplayName} {d.Version} is no longer offered in the catalog, so its files cannot be restored. Use Reinstall to install a version that is.");
        Report(progress, product, OpKind.Repair, OpStage.Verifying, 0, "Checking files");
        var before = await FileVerifier.VerifyAsync(d.Build, d.Vst3Dir!, Fraction(progress, product, OpKind.Repair, OpStage.Verifying, "Checking files"), ct).ConfigureAwait(false);
        if (before.Ok)
        {
            TouchReceipt(product, d);
            return new OpResult(true, OpStage.Done, $"Installation verified: all {before.Total} files of {product.DisplayName} {d.Version} are intact. Nothing to repair.", before);
        }
        return await InstallAsync(product, OpKind.Repair, d.Build, progress, ct, before).ConfigureAwait(false);
    }

    private async Task<OpResult> UninstallAsync(CatalogProduct product, IProgress<OpProgress> progress, CancellationToken ct)
    {
        var d = detector.Detect(product, ct);
        if (d.Record is null)
            return new OpResult(false, OpStage.Failed, d.IsInstalled
                ? $"{product.DisplayName} was not installed by its installer. The launcher only removes what an installer owns; delete {string.Join(", ", d.Copies.Select(c => c.Path))} by hand if you want it gone."
                : $"{product.DisplayName} is not installed.");
        var family = d.Build?.Installer.Family ?? product.Releases[0].Installer.Family;
        var adapter = InstallerAdapter.For(family);
        string? latest = null;
        if (family == "xsetup")
        {
            var r = d.Build ?? product.Releases[0];   // the installed build's own uninstaller, else the newest
            latest = await packages.EnsureAsync(product.ProductId, r.Version, r.Installer, null, ct).ConfigureAwait(false);
        }
        var lockers = locks.FindLockers(BundleFiles(d));
        if (lockers.Count > 0)
            return new OpResult(false, OpStage.WaitingForApp,
                $"{string.Join(", ", lockers.Select(l => l.Name).Distinct())} is using {product.DisplayName}. Close it, then press Retry.", Lockers: lockers);
        var preserved = PreserveUserFiles(product, d);
        ct.ThrowIfCancellationRequested();
        var opId = Guid.NewGuid().ToString("N")[..12];
        journal.Write(new JournalEntry(opId, product.ProductId, product.DisplayName, OpKind.Uninstall.ToString(), d.Version?.ToString(), null, "uninstaller", _clock.GetUtcNow()));
        var logFile = Path.Combine(paths.Logs, $"{product.ProductId}-uninstall-{opId}.log");
        var (exe, args) = adapter.Uninstaller(d.Record, latest, logFile);
        Report(progress, product, OpKind.Uninstall, OpStage.Installing, null, $"Removing {product.DisplayName} (Windows asks for permission)");
        var code = await runner.RunElevatedAsync(exe, args, CancellationToken.None).ConfigureAwait(false);
        log.Info($"uninstall {product.ProductId}: exit {code}");

        // Inno and NSIS uninstallers hand over to a copy of themselves and return at once: wait for the result
        Report(progress, product, OpKind.Uninstall, OpStage.Verifying, null, "Waiting for the uninstaller to finish");
        var deadline = _clock.GetUtcNow() + UninstallWait;
        Detection after;
        bool leftovers;
        while (true)
        {
            after = detector.Detect(product, CancellationToken.None);
            // some uninstallers remove only their own files: what the user added stays, and the removal is complete
            leftovers = Directory.Exists(d.BundlePath) && Detector.HoldsOnlyUserFiles(product, d.BundlePath);
            var ownedGone = d.BundlePath is null || leftovers || !(Directory.Exists(d.BundlePath) || File.Exists(d.BundlePath));
            if (after.Record is null && ownedGone) break;
            if (_clock.GetUtcNow() > deadline)
            {
                journal.Clear();
                return new OpResult(false, OpStage.Failed, after.Record is not null
                    ? $"The uninstaller did not finish ({adapter.Describe(code)}). {product.DisplayName} is still installed."
                    : $"The installer record is gone but {d.BundlePath} is still there (in use?). Close your DAW and remove it, or run Repair after reinstalling.", PreservedFolder: preserved);
            }
            await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
        }
        receipts.Delete(product.ProductId);
        journal.Clear();
        var others = after.Copies.Where(c => !string.Equals(c.Path, d.BundlePath, StringComparison.OrdinalIgnoreCase)).ToList();
        var msg = $"{product.DisplayName} was removed. Your presets and settings were not touched.";
        if (preserved is not null) msg += $" Files you had added inside the plug-in folder were saved to {preserved}.";
        if (leftovers) msg += $" Its uninstaller also left them in {d.BundlePath}; you can delete that folder.";
        if (others.Count > 0) msg += $" Another copy is still present (not managed by the launcher): {string.Join(", ", others.Select(o => o.Path))}.";
        return new OpResult(true, OpStage.Done, msg, PreservedFolder: preserved);
    }

    /// <summary>On start: if a previous run was interrupted, find out what is actually installed now.</summary>
    public string? Recover(IReadOnlyList<CatalogProduct> products)
    {
        var j = journal.Read();
        if (j is null) return null;
        journal.Clear();
        var p = products.FirstOrDefault(x => x.ProductId == j.ProductId);
        if (p is null) return $"An earlier {j.Kind.ToLowerInvariant()} of {j.DisplayName} was interrupted.";
        var d = detector.Detect(p, CancellationToken.None);
        if (j.Kind == nameof(OpKind.Uninstall))
            return d.Record is null ? $"The interrupted removal of {j.DisplayName} completed." : $"The removal of {j.DisplayName} was interrupted; {j.DisplayName} {d.Version} is still installed.";
        if (j.Step == "download")
            return $"The download of {j.DisplayName} {j.ToVersion} was interrupted before anything changed. It resumes when you start it again.";
        if (d.Version?.ToString() == j.ToVersion && d.Build is not null && d.Vst3Dir is not null)
        {
            var v = FileVerifier.Verify(d.Build, d.Vst3Dir, null, CancellationToken.None);
            if (v.Ok)
            {
                receipts.Save(new Receipt(p.ProductId, d.Build.Version, d.Build.BuildId, d.Build.Installer.Sha256, d.Build.Installer.Family,
                    d.Build.Installer.UninstallKey, d.BundlePath!, d.Build.ManifestSha256, j.Kind, j.StartedUtc, _clock.GetUtcNow()));
                return $"{j.DisplayName} {j.ToVersion} finished installing after the launcher closed, and its files verified.";
            }
            return $"The {j.Kind.ToLowerInvariant()} of {j.DisplayName} was interrupted; {j.ToVersion} is installed but {v.Problems} file(s) differ. Use Repair.";
        }
        return d.Version is null
            ? $"The {j.Kind.ToLowerInvariant()} of {j.DisplayName} was interrupted and it is not installed now."
            : $"The {j.Kind.ToLowerInvariant()} of {j.DisplayName} was interrupted; {j.DisplayName} {d.Version} is still installed and usable.";
    }

    /// <summary>Files inside the managed bundle that no published build contains are the producer's: copy them
    /// out before an installer replaces the bundle (installers delete the whole bundle folder first).</summary>
    private string? PreserveUserFiles(CatalogProduct product, Detection d)
    {
        if (d.BundlePath is null || !Directory.Exists(d.BundlePath) || d.Vst3Dir is null) return null;
        var published = new HashSet<string>(product.Releases.SelectMany(r => r.Files).Select(f => f.Path.Replace('/', Path.DirectorySeparatorChar)), StringComparer.OrdinalIgnoreCase);
        var extra = Directory.EnumerateFiles(d.BundlePath, "*", SearchOption.AllDirectories)
            .Where(f => !published.Contains(Path.GetRelativePath(d.Vst3Dir, f)) && !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            .Take(5000).ToList();
        if (extra.Count == 0) return null;
        // a folder of its own: a second operation in the same second (a one-file plug-in repairs that fast) gets
        // "… (2)", so an earlier copy is never overwritten and the operation never fails on "already exists"
        var stamp = Path.Combine(paths.Preserved, product.DisplayName, _clock.GetUtcNow().ToString("yyyy-MM-dd HHmmss"));
        var dest = stamp;
        for (var n = 2; Directory.Exists(dest); n++) dest = $"{stamp} ({n})";
        foreach (var f in extra)
        {
            var target = Path.Combine(dest, Path.GetRelativePath(d.Vst3Dir, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: false);
        }
        log.Info($"preserved {extra.Count} user file(s) from {d.BundlePath}");
        return dest;
    }

    private static IReadOnlyList<string> BundleFiles(Detection d)
    {
        if (d.BundlePath is null) return [];
        if (File.Exists(d.BundlePath)) return [d.BundlePath];
        if (!Directory.Exists(d.BundlePath)) return [];
        // the binary first: it is the file a DAW keeps open
        return Directory.EnumerateFiles(d.BundlePath, "*", SearchOption.AllDirectories)
            .OrderBy(f => f.Contains($"{Path.DirectorySeparatorChar}x86_64-win{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Take(64).ToList();
    }

    private void TouchReceipt(CatalogProduct product, Detection d)
    {
        var r = receipts.Get(product.ProductId);
        if (r is not null && r.Version == d.Version?.ToString()) receipts.Save(r with { LastVerifiedUtc = _clock.GetUtcNow() });
    }

    private OpResult Done(bool ok, OpStage stage, string message, VerifyResult? v, string? preserved, int repaired = 0)
    {
        journal.Clear();
        return new OpResult(ok, stage, message, v, PreservedFolder: preserved, Repaired: repaired);
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static void Report(IProgress<OpProgress>? p, CatalogProduct product, OpKind kind, OpStage stage, double? fraction, string message) =>
        p?.Report(new OpProgress(product.ProductId, kind, stage, fraction, message));

    private static IProgress<double>? Fraction(IProgress<OpProgress>? p, CatalogProduct product, OpKind kind, OpStage stage, string message) =>
        p is null ? null : new ThrottledProgress(f => p.Report(new OpProgress(product.ProductId, kind, stage, f, message)));

    private sealed class OrderedProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class ThrottledProgress(Action<double> report) : IProgress<double>
    {
        private long _last;
        public void Report(double value)
        {
            var now = Environment.TickCount64;
            if (value < 1 && now - Interlocked.Read(ref _last) < 125) return;   // at most ~8 updates per second
            Interlocked.Exchange(ref _last, now);
            report(value);
        }
    }
}
