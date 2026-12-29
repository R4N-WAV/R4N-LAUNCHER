using System.Net;
using System.Text;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Tests;

/// <summary>A small world: a VST3 folder, a fake registry, a fake installer that writes real files, a scripted
/// download server. All SYNTHETIC: it tests the launcher's logic, not a real installer.</summary>
public sealed class World : IDisposable
{
    public TempDir Tmp { get; } = new();
    public FakeRegistry Registry { get; } = new();
    public FakeLocations Locations { get; }
    public FakeLocks Locks { get; } = new();
    public FakeSystem System { get; } = new();
    public FakeInstallerRunner Runner { get; }
    public AppPaths Paths { get; }
    public Detector Detector { get; }
    public OperationEngine Engine { get; }
    public ReceiptStore Receipts { get; }
    public Journal Journal { get; }
    public Dictionary<string, byte[]> Served { get; } = [];
    public string Vst3 => Locations.SystemRoot;

    public CatalogProduct Product { get; }
    public Dictionary<string, (CatalogRelease R, Dictionary<string, byte[]> Files, byte[] Installer)> Builds { get; } = [];

    public World(params string[] versions) : this(null, versions) { }

    /// <summary>With <paramref name="clock"/>, operations see that time (a frozen clock: several in the same second).</summary>
    public World(TimeProvider? clock, params string[] versions)
    {
        lock (InstallerAdapter.ExtraUninstallerRoots)
            if (!InstallerAdapter.ExtraUninstallerRoots.Contains(global::System.IO.Path.GetTempPath())) InstallerAdapter.ExtraUninstallerRoots.Add(global::System.IO.Path.GetTempPath());
        Locations = new FakeLocations(Tmp.Sub(Path.Combine("CommonFiles", "VST3")), Tmp.Sub(Path.Combine("User", "VST3")));
        Runner = new FakeInstallerRunner(Registry, Locations.SystemRoot);
        Paths = new AppPaths(Tmp.Sub("app"), Tmp.Sub("preserved"));
        Detector = new Detector(Registry, Locations);
        Receipts = new ReceiptStore(Paths.Receipts);
        Journal = new Journal(Paths.JournalFile);
        var http = new SafeHttp(new ScriptedHandler(req =>
            Served.TryGetValue(req.RequestUri!.ToString(), out var b)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b) }
                : new HttpResponseMessage(HttpStatusCode.NotFound)));
        var store = new PackageStore(Paths.Packages, http, System);
        Engine = new OperationEngine(store, Detector, Runner, Locks, System, Receipts, Journal, Paths, Log.Null, clock);
        OperationEngine.UninstallWait = TimeSpan.FromSeconds(2);

        var releases = new List<CatalogRelease>();
        foreach (var v in versions.DefaultIfEmpty("1.0.0"))
        {
            var files = new Dictionary<string, byte[]>
            {
                ["Test.vst3/Contents/x86_64-win/Test.vst3"] = Encoding.UTF8.GetBytes("plug-in binary " + v),
                ["Test.vst3/Contents/Resources/factory.preset"] = Encoding.UTF8.GetBytes("factory preset " + v),
            };
            var inst = Encoding.UTF8.GetBytes("setup " + v);
            var r = Samples.Release(v, files: files, installer: inst);
            Served[r.Installer.Url] = inst;
            Runner.Register(r, files, inst);
            Builds[v] = (r, files, inst);
            releases.Add(r);
        }
        Product = Samples.Product("r4n.test", releases.OrderByDescending(r => r.SemVer).ToArray());
    }

    public Task<OpResult> Run(OpKind kind, string? version = null, CancellationToken ct = default) =>
        Engine.RunAsync(new OpRequest(Product, kind, version is null ? null : Builds[version].R), new Progress<OpProgress>(), ct);

    public string Bundle(string rel = "") => Path.Combine(Vst3, "Test.vst3", rel.Replace('/', Path.DirectorySeparatorChar));

    public void Dispose() => Tmp.Dispose();
}

public class DetectorTests
{
    [Fact]
    public async Task Detects_installer_record_and_identifies_build_by_fingerprint()
    {
        using var w = new World("1.0.0", "1.1.0");
        Assert.False(w.Detector.Detect(w.Product).IsInstalled);
        Assert.True((await w.Run(OpKind.Install, "1.0.0")).Success);
        var d = w.Detector.Detect(w.Product);
        Assert.True(d.Manageable);
        Assert.Equal("1.0.0", d.Version!.ToString());
        Assert.Equal(VersionEvidence.RecordAndFingerprint, d.Evidence);
        Assert.Equal(w.Bundle(), d.BundlePath);
        Assert.Empty(d.Notes);
    }

    [Fact]
    public void Hand_copied_bundle_is_detected_but_not_managed()
    {
        using var w = new World("1.0.0");
        foreach (var (p, b) in w.Builds["1.0.0"].Files)
        {
            var t = Path.Combine(w.Locations.UserRoot, p.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.WriteAllBytes(t, b);
        }
        var d = w.Detector.Detect(w.Product);
        Assert.True(d.IsInstalled);
        Assert.False(d.Manageable);
        Assert.Equal("1.0.0", d.Version!.ToString());
        Assert.Equal(VersionEvidence.FileFingerprint, d.Evidence);
        Assert.Contains(d.Notes, n => n.Contains("without its installer record"));
    }

    [Fact]
    public async Task Unknown_legacy_build_shows_version_unknown_with_paths()
    {
        using var w = new World("1.0.0");
        Assert.True((await w.Run(OpKind.Install, "1.0.0")).Success);
        var rec = w.Registry.Entries.Values.Single();
        w.Registry.Entries[rec.KeyName] = rec with { DisplayVersion = null };
        File.WriteAllText(w.Bundle("Contents/x86_64-win/Test.vst3"), "some other build");
        var d = w.Detector.Detect(w.Product);
        Assert.True(d.VersionUnknown);
        Assert.Contains(d.Notes, n => n.Contains("does not match any published build"));
    }

    [Fact]
    public async Task Machine_and_user_duplicates_are_listed()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        Directory.CreateDirectory(Path.Combine(w.Locations.UserRoot, "Test.vst3"));
        var d = w.Detector.Detect(w.Product);
        Assert.True(d.HasDuplicates);
        Assert.Equal(2, d.Copies.Count);
        Assert.Equal(w.Bundle(), d.BundlePath);
    }

    [Fact]
    public async Task Record_and_files_disagreeing_is_reported_and_files_win()
    {
        using var w = new World("1.0.0", "1.1.0");
        await w.Run(OpKind.Install, "1.1.0");
        var rec = w.Registry.Entries.Values.Single();
        w.Registry.Entries[rec.KeyName] = rec with { DisplayVersion = "1.0.0" };
        var d = w.Detector.Detect(w.Product);
        Assert.Equal("1.1.0", d.Version!.ToString());
        Assert.Contains(d.Notes, n => n.Contains("Apps & Features says 1.0.0"));
    }
}

public class OperationEngineTests
{
    [Fact]
    public async Task Install_update_rollback_uninstall_reinstall_cycle()
    {
        using var w = new World("1.0.0", "1.1.0");
        var r = await w.Run(OpKind.Install, "1.0.0");
        Assert.True(r.Success, r.Message);
        Assert.Equal("1.0.0", w.Receipts.Get("r4n.test")!.Version);

        r = await w.Run(OpKind.Update, "1.1.0");
        Assert.True(r.Success, r.Message);
        Assert.Equal("1.1.0", w.Detector.Detect(w.Product).Version!.ToString());

        r = await w.Run(OpKind.Rollback, "1.0.0");
        Assert.True(r.Success, r.Message);
        Assert.Equal("1.0.0", w.Detector.Detect(w.Product).Version!.ToString());

        r = await w.Run(OpKind.Uninstall);
        Assert.True(r.Success, r.Message);
        Assert.False(w.Detector.Detect(w.Product).IsInstalled);
        Assert.Null(w.Receipts.Get("r4n.test"));
        Assert.False(Directory.Exists(w.Bundle()));

        r = await w.Run(OpKind.Install, "1.1.0");
        Assert.True(r.Success, r.Message);
        Assert.Null(w.Journal.Read());
    }

    [Fact]
    public async Task Installer_args_come_from_the_fixed_adapter()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        var args = w.Runner.Calls.Single().Args;
        Assert.Contains("/VERYSILENT", args);
        Assert.Contains("/NOCLOSEAPPLICATIONS", args);
        Assert.Contains(args, a => a.StartsWith("/LOG=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Repair_restores_damaged_and_missing_files_and_keeps_user_files()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        File.WriteAllText(w.Bundle("Contents/Resources/factory.preset"), "damaged");
        File.Delete(w.Bundle("Contents/x86_64-win/Test.vst3"));
        File.WriteAllText(w.Bundle("Contents/Resources/my own preset.preset"), "mine");

        var check = await w.Engine.CheckAsync(w.Product, null, default);
        Assert.False(check.Success);
        // with the binary gone the build is identified by the installer record
        var r = await w.Run(OpKind.Repair);
        Assert.True(r.Success, r.Message);
        Assert.Equal(2, r.Repaired);
        Assert.True((await w.Engine.CheckAsync(w.Product, null, default)).Success);
        Assert.NotNull(r.PreservedFolder);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(r.PreservedFolder!, "Test.vst3", "Contents", "Resources", "my own preset.preset")));
    }

    /// <summary>Two repairs in the same second (a one-file plug-in repairs that fast) each keep the producer's files,
    /// in folders of their own; the first copy is never overwritten. 1.2.0 failed the second with "already exists".</summary>
    [Fact]
    public async Task Repairs_in_the_same_second_each_keep_user_files()
    {
        using var w = new World(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 21, 26, 0, TimeSpan.Zero)), "1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        var folders = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            // still in the bundle (an installer that overwrites in place, as Ringo's does, leaves it there)
            File.WriteAllText(w.Bundle("Contents/Resources/my own preset.preset"), "mine");
            File.Delete(w.Bundle("Contents/x86_64-win/Test.vst3"));          // the installer reruns and replaces the bundle
            var r = await w.Run(OpKind.Repair);
            Assert.True(r.Success, r.Message);
            Assert.NotNull(r.PreservedFolder);
            Assert.Equal("mine", File.ReadAllText(Path.Combine(r.PreservedFolder!, "Test.vst3", "Contents", "Resources", "my own preset.preset")));
            folders.Add(r.PreservedFolder!);
        }
        Assert.Equal(3, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.EndsWith("2026-12-15 212600", folders[0]);
        Assert.EndsWith("2026-12-15 212600 (2)", folders[1]);
    }

    [Fact]
    public async Task Repair_of_intact_install_changes_nothing()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        var calls = w.Runner.Calls.Count;
        var r = await w.Run(OpKind.Repair);
        Assert.True(r.Success);
        Assert.Contains("Nothing to repair", r.Message);
        Assert.Equal(calls, w.Runner.Calls.Count);
    }

    [Fact]
    public async Task Repair_with_unknown_version_does_not_guess()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        var rec = w.Registry.Entries.Values.Single();
        w.Registry.Entries[rec.KeyName] = rec with { DisplayVersion = "0.9.0" };
        File.WriteAllText(w.Bundle("Contents/x86_64-win/Test.vst3"), "unknown build");
        var calls = w.Runner.Calls.Count;
        var r = await w.Run(OpKind.Repair);
        Assert.False(r.Success);
        Assert.Contains("Reinstall", r.Message);
        Assert.Equal(calls, w.Runner.Calls.Count);
    }

    [Fact]
    public async Task Locked_plugin_waits_without_running_the_installer_and_retry_reuses_the_download()
    {
        using var w = new World("1.0.0", "1.1.0");
        await w.Run(OpKind.Install, "1.0.0");
        w.Locks.Lockers.Add(new LockingApp(1234, "FL Studio"));
        var r = await w.Run(OpKind.Update, "1.1.0");
        Assert.Equal(OpStage.WaitingForApp, r.Stage);
        Assert.Contains("FL Studio", r.Message);
        Assert.Single(w.Runner.Calls);                  // only the first install ran
        w.Locks.Lockers.Clear();
        var requestsBefore = w.Served.Count;
        r = await w.Run(OpKind.Update, "1.1.0");
        Assert.True(r.Success, r.Message);
    }

    [Fact]
    public async Task Declined_uac_leaves_everything_as_it_was()
    {
        using var w = new World("1.0.0", "1.1.0");
        await w.Run(OpKind.Install, "1.0.0");
        w.Runner.CancelUac = true;
        var r = await w.Run(OpKind.Update, "1.1.0");
        Assert.Equal(OpStage.Cancelled, r.Stage);
        Assert.Contains("permission prompt", r.Message);
        Assert.Equal("1.0.0", w.Detector.Detect(w.Product).Version!.ToString());
        Assert.Null(w.Journal.Read());
    }

    [Fact]
    public async Task Zero_exit_code_with_wrong_files_is_not_reported_as_success()
    {
        using var w = new World("1.0.0");
        w.Runner.WriteWrongFiles = true;
        var r = await w.Run(OpKind.Install, "1.0.0");
        Assert.False(r.Success);
        Assert.Null(w.Receipts.Get("r4n.test"));
    }

    [Fact]
    public async Task Installer_failure_reports_the_current_state()
    {
        using var w = new World("1.0.0", "1.1.0");
        await w.Run(OpKind.Install, "1.0.0");
        w.Runner.ExitCode = 4;
        var r = await w.Run(OpKind.Update, "1.1.0");
        Assert.False(r.Success);
        Assert.Contains("rolled back", r.Message);
        Assert.Contains("Test 1.0.0 is installed", r.Message);
    }

    [Fact]
    public async Task Inno_in_use_exit_code_becomes_waiting()
    {
        using var w = new World("1.0.0", "1.1.0");
        await w.Run(OpKind.Install, "1.0.0");
        w.Runner.ExitCode = 7;
        var r = await w.Run(OpKind.Update, "1.1.0");
        Assert.Equal(OpStage.WaitingForApp, r.Stage);
    }

    [Fact]
    public async Task Cancel_before_the_installer_changes_nothing()
    {
        using var w = new World("1.0.0");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = await w.Run(OpKind.Install, "1.0.0", cts.Token);
        Assert.Equal(OpStage.Cancelled, r.Stage);
        Assert.Empty(w.Runner.Calls);
        Assert.False(w.Detector.Detect(w.Product).IsInstalled);
    }

    [Fact]
    public async Task Disk_full_is_refused_before_changes()
    {
        using var w = new World("1.0.0");
        w.System.Free = 10;
        var r = await w.Run(OpKind.Install, "1.0.0");
        Assert.False(r.Success);
        Assert.Contains("disk space", r.Message);
        Assert.Empty(w.Runner.Calls);
    }

    [Fact]
    public async Task Interrupted_run_is_reconciled_on_next_start()
    {
        using var w = new World("1.0.0");
        // the launcher dies while the installer runs; the installer itself completes
        w.Runner.DuringRun = () => File.Copy(w.Paths.JournalFile, w.Paths.JournalFile + ".snapshot", true);
        await w.Run(OpKind.Install, "1.0.0");
        File.Copy(w.Paths.JournalFile + ".snapshot", w.Paths.JournalFile, true);
        w.Receipts.Delete("r4n.test");
        var msg = w.Engine.Recover([w.Product]);
        Assert.Contains("finished installing after the launcher closed", msg);
        Assert.NotNull(w.Receipts.Get("r4n.test"));
        Assert.Null(w.Journal.Read());
    }

    [Fact]
    public async Task Uninstall_that_leaves_only_the_users_own_files_is_a_success()
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        File.WriteAllText(w.Bundle("Contents/Resources/mine.preset"), "mine");
        w.Runner.RemovesOnlyItsOwnFiles = true;
        var r = await w.Run(OpKind.Uninstall);
        Assert.True(r.Success, r.Message);
        Assert.Contains("was removed", r.Message);
        Assert.Contains(w.Bundle(), r.Message);                       // says where they still are
        Assert.Equal("mine", File.ReadAllText(w.Bundle("Contents/Resources/mine.preset")));   // the launcher deletes nothing
        Assert.True(File.Exists(Path.Combine(r.PreservedFolder!, "Test.vst3", "Contents", "Resources", "mine.preset")));
        Assert.False(w.Detector.Detect(w.Product).IsInstalled);       // not listed as a plug-in of unknown version
        Assert.Null(w.Receipts.Get("r4n.test"));
        r = await w.Run(OpKind.Install, "1.0.0");
        Assert.True(r.Success, r.Message);
    }

    [Theory]
    [InlineData("Test.vst3/Contents/x86_64-win/Test.vst3")]
    [InlineData("Test.vst3/Contents/Resources/factory.preset")]
    public async Task Uninstall_that_leaves_a_published_file_is_still_a_failure(string left)
    {
        using var w = new World("1.0.0");
        await w.Run(OpKind.Install, "1.0.0");
        w.Runner.RemovesOnlyItsOwnFiles = true;
        w.Runner.UninstallerLeaves = left;
        var r = await w.Run(OpKind.Uninstall);
        Assert.False(r.Success);
        Assert.Contains("is still there", r.Message);
        Assert.True(w.Detector.Detect(w.Product).IsInstalled);
    }

    [Fact]
    public async Task Hand_copied_install_is_not_uninstalled()
    {
        using var w = new World("1.0.0");
        Directory.CreateDirectory(w.Bundle("Contents"));
        var r = await w.Run(OpKind.Uninstall);
        Assert.False(r.Success);
        Assert.Contains("not installed by its installer", r.Message);
        Assert.True(Directory.Exists(w.Bundle()));
    }

    [Fact]
    public async Task Tampered_download_is_rejected_before_anything_runs()
    {
        using var w = new World("1.0.0");
        w.Served[w.Builds["1.0.0"].R.Installer.Url] = Encoding.UTF8.GetBytes("setup 1.0.X");
        var r = await w.Run(OpKind.Install, "1.0.0");
        Assert.False(r.Success);
        Assert.Contains("does not match the signed catalog", r.Message);
        Assert.Empty(w.Runner.Calls);
    }

    [Fact]
    public async Task Only_one_operation_at_a_time()
    {
        using var w = new World("1.0.0");
        var gate = new TaskCompletionSource();
        w.Runner.DuringRun = () => gate.Task.Wait();
        var first = Task.Run(() => w.Run(OpKind.Install, "1.0.0"));
        while (w.Runner.Calls.Count == 0) await Task.Delay(10);
        var second = await w.Run(OpKind.Install, "1.0.0");
        Assert.False(second.Success);
        Assert.Contains("Another installation is running", second.Message);
        gate.SetResult();
        Assert.True((await first).Success);
    }
}

public class InstallerAdapterTests
{
    [Fact]
    public void Unknown_family_is_refused() => Assert.Throws<NotSupportedException>(() => InstallerAdapter.For("msi"));

    [Theory]
    [InlineData("\"/opt/x/unins000.exe\"", "/opt/x/unins000.exe")]
    [InlineData("/opt/x/unins000.exe /SILENT", "/opt/x/unins000.exe")]
    public void Uninstaller_path_is_parsed(string s, string expected)
    {
        var dir = Path.Combine(Path.GetTempPath(), "r4n-adapter-test");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "unins000.exe"), "");
        lock (InstallerAdapter.ExtraUninstallerRoots)
            if (!InstallerAdapter.ExtraUninstallerRoots.Contains(Path.GetTempPath())) InstallerAdapter.ExtraUninstallerRoots.Add(Path.GetTempPath());
        var got = InstallerAdapter.UninstallerPath(s.Replace("/opt/x", dir));
        Assert.Equal(Path.GetFullPath(expected.Replace("/opt/x", dir)), got);
    }

    [Fact]
    public void Uninstaller_outside_program_files_is_refused_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var file = Path.Combine(Path.GetTempPath(), "r4n-evil", "unins000.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        Assert.Throws<InvalidOperationException>(() => InstallerAdapter.UninstallerPathFor($"\"{file}\"", []));
    }

    [Fact]
    public void X_removal_uses_a_verified_current_setup()
    {
        var (exe, args) = new XSetupAdapter().Uninstaller(new UninstallEntry("X", "HKLM", "X", "0.5.1", "C:/VST3", "\"C:/old/X Setup.exe\" --uninstall allusers", null, "R4N"), "/cache/X-1.0.0.exe", "/tmp/x.log");
        Assert.Equal("/cache/X-1.0.0.exe", exe);
        Assert.Equal(["--quiet-uninstall", "allusers", "--log", "/tmp/x.log"], args);
    }

    [Theory]
    [InlineData("inno", 0, InstallerOutcome.Success)] [InlineData("inno", 7, InstallerOutcome.InUse)] [InlineData("inno", 5, InstallerOutcome.Cancelled)] [InlineData("inno", 4, InstallerOutcome.Failed)]
    [InlineData("nsis", 0, InstallerOutcome.Success)] [InlineData("nsis", 2, InstallerOutcome.InUse)]
    [InlineData("xsetup", 0, InstallerOutcome.Success)] [InlineData("xsetup", 1, InstallerOutcome.Failed)]
    public void Exit_codes(string family, int code, InstallerOutcome expected) => Assert.Equal(expected, InstallerAdapter.For(family).Interpret(code));

    [Theory]
    [InlineData("a", "a")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("/LOG=C:\\Users\\A B\\x.log", "\"/LOG=C:\\Users\\A B\\x.log\"")]
    [InlineData("C:\\dir\\", "C:\\dir\\")]
    [InlineData("C:\\a b\\", "\"C:\\a b\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    public void Windows_argument_quoting(string arg, string expected) => Assert.Equal(expected, WindowsInstallerRunner.Quote(arg));
}
