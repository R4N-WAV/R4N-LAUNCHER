using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Trust;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

// R4N Launcher acceptance run on Windows with REAL packages: the published signed catalog, the products'
// own installers (Inno Setup, NSIS, X Setup), the real registry, Restart Manager and file system.
// Every row says what was exercised and what was observed. Writes acceptance-report.md.

[assembly: SupportedOSPlatform("windows")]

var report = new StringBuilder();
var failures = 0;
var root = Path.Combine(Path.GetTempPath(), "r4n-acceptance");
if (Directory.Exists(root)) Directory.Delete(root, true);
var paths = new AppPaths(root, Path.Combine(root, "preserved"));
var log = new Log(paths.Logs);
var http = new SafeHttp();
var settings = new Settings();
var locations = new WindowsVst3Locations(() => settings.CustomVst3Folders);
var registry = new WindowsUninstallRegistry();
var detector = new Detector(registry, locations);
var system = new WindowsSystemInfo();
var packages = new PackageStore(paths.Packages, http, system, log);
var receipts = new ReceiptStore(paths.Receipts);
var engine = new OperationEngine(packages, detector, new WindowsInstallerRunner(), new RestartManagerLockInspector(), system,
                                 receipts, new Journal(paths.JournalFile), paths, log);
var only = args.Length > 0 ? args[0].Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet() : null;

void Row(string scenario, bool ok, string evidence)
{
    if (!ok) failures++;
    var line = $"| {scenario} | {(ok ? "PASS" : "**FAIL**")} | {evidence.Replace("|", "/").ReplaceLineEndings(" ")} |";
    report.AppendLine(line);
    Console.WriteLine(line);
}

async Task<OpResult> Run(CatalogProduct p, OpKind k, CatalogRelease? r)
{
    var sw = Stopwatch.StartNew();
    var res = await engine.RunAsync(new OpRequest(p, k, r), new Progress<OpProgress>(), CancellationToken.None);
    Console.WriteLine($"   {k} {p.ProductId} {r?.Version}: {res.Stage} in {sw.Elapsed.TotalSeconds:0.0}s: {res.Message}");
    return res;
}

report.AppendLine($"# R4N Launcher acceptance run (real packages)\n");
report.AppendLine($"- Machine: {Environment.MachineName}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, build {system.WindowsBuild}, {Environment.ProcessorCount} logical CPUs");
report.AppendLine($"- Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; elevated: {new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)}");
report.AppendLine($"- Started: {DateTimeOffset.UtcNow:u}\n");
report.AppendLine("| Scenario | Result | Evidence |\n|---|---|---|");

// 1. the real catalog, verified with the embedded public-good Sigstore root
var catalog = new CatalogService(http, paths.CatalogCache, new SigstoreVerifier(SigstoreTrustRoot.Embedded()), SignerPolicy.R4NCatalog, log: log);
var state = await catalog.RefreshAsync();
var feed = state.Feed;
Row("Signed catalog downloads and verifies (Sigstore, catalog workflow identity)", feed is not null,
    feed is null ? state.LastError ?? "no feed" : $"sequence {feed.Sequence}, {feed.Products.Count} products: {string.Join(", ", feed.Products.Select(p => $"{p.DisplayName} {string.Join("/", p.Releases.Select(r => r.Version + (r.IsBeta ? "β" : "")))}"))}; problems: {state.Problems.Count}");
if (feed is null) return Finish();
var tamperedOk = false;
try
{
    var raw = File.ReadAllText(Path.Combine(paths.CatalogCache, "catalog.json"));
    var env = System.Text.Json.JsonSerializer.Deserialize<CatalogEnvelope>(raw, CatalogFeed.Json)!;
    var payload = Encoding.UTF8.GetString(Convert.FromBase64String(env.Payload)).Replace("\"sequence\":", "\"sequence\":1");
    tamperedOk = !new SigstoreVerifier(SigstoreTrustRoot.Embedded()).Verify(Encoding.UTF8.GetBytes(payload), env.SigstoreBundle, SignerPolicy.R4NCatalog).Valid;
}
catch (Exception ex) { Console.WriteLine(ex); }
Row("Tampered catalog payload is rejected", tamperedOk, "one field changed in the real payload; signature check fails");

var launcher = SemVersion.Parse("1.0.0");
foreach (var product in feed.Products.OrderBy(p => p.DisplayName))
{
    if (only is not null && !only.Contains(product.ProductId)) continue;
    var sel = ReleaseSelector.Select(product, null, includeBeta: false, launcher, system.WindowsBuild);
    var latest = sel.Latest;
    if (latest is null) { Row($"{product.DisplayName}: stable release available", false, "no eligible stable release"); continue; }
    var before = detector.Detect(product);
    if (before.IsInstalled) { Row($"{product.DisplayName}: clean machine", false, $"already installed: {string.Join(", ", before.Copies.Select(c => c.Path))}"); continue; }

    // install
    var r = await Run(product, OpKind.Install, latest);
    var d = detector.Detect(product);
    Row($"{product.DisplayName} {latest.Version}: install through its {latest.Installer.Family} installer", r.Success && d.Manageable && d.Version == latest.SemVer,
        $"{r.Message} Detected {d.Version} via {d.Evidence}; bundle {d.BundlePath}; record {d.Record?.Hive}\\{d.Record?.KeyName}");
    if (!r.Success) continue;

    // read-only check
    var check = await engine.CheckAsync(product, null, CancellationToken.None);
    Row($"{product.DisplayName}: check installed files (read-only)", check.Success, check.Message);

    // damage a factory file and add a user file, then repair
    var victim = latest.Files.OrderBy(f => f.Path.Contains("/x86_64-win/") ? 1 : 0).ThenBy(f => f.Size).First();
    var victimPath = FileVerifier.ToLocal(d.Vst3Dir!, victim.Path);
    File.WriteAllText(victimPath, "damaged by the acceptance run");
    var userFile = Path.Combine(d.BundlePath!, "Contents", "Resources", "my-own-preset.r4ntest");
    Directory.CreateDirectory(Path.GetDirectoryName(userFile)!);
    File.WriteAllText(userFile, "user data");
    var damaged = await engine.CheckAsync(product, null, CancellationToken.None);
    var rep = await Run(product, OpKind.Repair, null);
    var after = await engine.CheckAsync(product, null, CancellationToken.None);
    var preservedOk = rep.PreservedFolder is { } pf && File.Exists(Path.Combine(pf, Path.GetRelativePath(d.Vst3Dir!, userFile)));
    Row($"{product.DisplayName}: repair a damaged file, keep a user file", !damaged.Success && rep.Success && after.Success && preservedOk,
        $"before: {damaged.Message} Repair: {rep.Message} After: {after.Message} User file kept at: {rep.PreservedFolder ?? "(none)"}");

    // a running app holding the plug-in open blocks the update/repair; Restart Manager names it
    var binary = latest.Files.FirstOrDefault(f => f.Path.Contains("/x86_64-win/"));
    if (binary is not null)
    {
        var binPath = FileVerifier.ToLocal(d.Vst3Dir!, binary.Path);
        OpResult locked;
        using (new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            File.WriteAllText(victimPath, "damaged again");
            locked = await Run(product, OpKind.Repair, null);
        }
        var retry = await Run(product, OpKind.Repair, null);
        Row($"{product.DisplayName}: locked plug-in waits, retry succeeds", locked.Stage == OpStage.WaitingForApp && retry.Success,
            $"while open: {locked.Stage}: {locked.Message} | after closing: {retry.Message}");
    }

    // duplicate copy in the per-user folder is reported with paths
    var dup = Path.Combine(locations.UserRoot, latest.Bundle.Name);
    Directory.CreateDirectory(Path.Combine(dup, "Contents"));
    var dd = detector.Detect(product);
    Row($"{product.DisplayName}: machine + user duplicate is reported", dd.HasDuplicates && dd.BundlePath == d.BundlePath,
        string.Join(" ; ", dd.Notes));
    Directory.Delete(dup, true);

    // uninstall: owned files gone, record gone, receipt gone
    var un = await Run(product, OpKind.Uninstall, null);
    var gone = detector.Detect(product);
    Row($"{product.DisplayName}: uninstall through its uninstaller", un.Success && !gone.IsInstalled && receipts.Get(product.ProductId) is null,
        $"{un.Message} After: installed={gone.IsInstalled}");
}

// update -> rollback -> update with a product that has two published versions (beta channel opt-in)
var multi = feed.Products.FirstOrDefault(p => p.Releases.Count >= 2 && (only is null || only.Contains(p.ProductId)));
if (multi is not null)
{
    var sel = ReleaseSelector.Select(multi, null, includeBeta: true, launcher, system.WindowsBuild);
    var newest = sel.Eligible[0];
    var older = sel.Eligible[1];
    var a = await Run(multi, OpKind.Install, older);
    var stableSel = ReleaseSelector.Select(multi, detector.Detect(multi).Version, includeBeta: false, launcher, system.WindowsBuild);
    var betaSel = ReleaseSelector.Select(multi, detector.Detect(multi).Version, includeBeta: true, launcher, system.WindowsBuild);
    Row($"{multi.DisplayName}: beta {newest.Version} offered only when beta is on", a.Success && stableSel.Update is null == newest.IsBeta && betaSel.Update?.Version == newest.Version,
        $"installed {older.Version}; stable-only update: {stableSel.Update?.Version ?? "none"}; with beta: {betaSel.Update?.Version ?? "none"}");
    var up = await Run(multi, OpKind.Update, newest);
    var v1 = detector.Detect(multi).Version;
    var down = await Run(multi, OpKind.Rollback, older);
    var v2 = detector.Detect(multi).Version;
    var up2 = await Run(multi, OpKind.Update, newest);
    var v3 = detector.Detect(multi).Version;
    var rm = await Run(multi, OpKind.Uninstall, null);
    Row($"{multi.DisplayName}: update {older.Version}→{newest.Version}, roll back, update again, uninstall",
        up.Success && down.Success && up2.Success && rm.Success && v1 == newest.SemVer && v2 == older.SemVer && v3 == newest.SemVer && !detector.Detect(multi).IsInstalled,
        $"versions observed: {v1} → {v2} → {v3}; removed: {!detector.Detect(multi).IsInstalled}");

    // installed outside the launcher (the official installer run directly) is detected and then managed
    var direct = await packages.EnsureAsync(multi.ProductId, older.Version, older.Installer, null, CancellationToken.None);
    var p = Process.Start(new ProcessStartInfo(direct, string.Join(' ', InstallerAdapter.For(older.Installer.Family).InstallArguments(Path.Combine(paths.Logs, "direct.log")).Select(x => x.Contains(' ') ? $"\"{x}\"" : x))) { UseShellExecute = false })!;
    p.WaitForExit();
    var pre = detector.Detect(multi);
    var upd = await Run(multi, OpKind.Update, newest);
    var post = detector.Detect(multi);
    await Run(multi, OpKind.Uninstall, null);
    Row($"{multi.DisplayName}: pre-existing install (official installer, outside the launcher) detected once and updated",
        pre.Manageable && pre.Version == older.SemVer && pre.Copies.Count == 1 && upd.Success && post.Version == newest.SemVer,
        $"detected {pre.Version} via {pre.Evidence} at {pre.BundlePath}; after update {post.Version}");
}

return Finish();

int Finish()
{
    report.AppendLine($"\nFinished {DateTimeOffset.UtcNow:u}. {failures} failure(s). Not covered here: FL Studio or any DAW loading the plug-ins, UAC prompts declined by a person, Windows 10/11 desktop editions (this runner is Windows Server).");
    File.WriteAllText("acceptance-report.md", report.ToString());
    Console.WriteLine($"\n{failures} failure(s); report: {Path.GetFullPath("acceptance-report.md")}");
    return failures == 0 ? 0 : 1;
}
