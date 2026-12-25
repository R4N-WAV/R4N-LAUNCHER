using System.Text;
using R4N.Launcher.Core.Manager;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Tests;

/// <summary>Plug-in manager: finding VST2/VST3/AAX plug-ins without loading them, matching them to FL Studio's plug-in
/// database (Installed list and favorites), and deleting a plug-in together with exactly its FL Studio entries.</summary>
public sealed class PluginManagerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "r4n-manager-" + Guid.NewGuid().ToString("N"));
    private string Vst3 => Path.Combine(_dir, "VST3");
    private string Vst2 => Path.Combine(_dir, "VSTPlugins");
    private string Aax => Path.Combine(_dir, "Avid", "Audio", "Plug-Ins");
    private string Db => Path.Combine(_dir, "Plugin database");

    public PluginManagerTests()
    {
        foreach (var d in new[] { Vst3, Vst2, Aax, Db }) Directory.CreateDirectory(d);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed record Folders(IReadOnlyList<PluginRoot> Roots, IReadOnlyList<string> FlStudioDatabases) : IPluginFolders;

    private Folders All() => new([new(Vst3, PluginFormat.Vst3), new(Vst2, PluginFormat.Vst2), new(Aax, PluginFormat.Aax)], [Db]);

    /// <summary>A minimal Windows DLL: headers, one section, and an export table with the given names.</summary>
    internal static byte[] Dll(bool x64, params string[] exports)
    {
        var buf = new byte[0x400];
        void U16(int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(buf, at);
        void U32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(buf, at);
        U16(0, 0x5A4D);
        U32(0x3C, 0x40);
        U32(0x40, 0x00004550);
        U16(0x44, x64 ? 0x8664 : 0x14c);
        U16(0x46, 1);                                       // sections
        var optSize = x64 ? 0xF0 : 0xE0;
        U16(0x54, optSize);
        var opt = 0x58;
        U16(opt, x64 ? 0x20b : 0x10b);
        var dirs = opt + (x64 ? 112 : 96);
        const uint va = 0x1000, raw = 0x200;
        U32(dirs, va);                                      // export directory RVA
        U32(dirs + 4, 0x100);
        var sec = opt + optSize;
        Encoding.ASCII.GetBytes(".edata").CopyTo(buf, sec);
        U32(sec + 8, 0x200);                                // virtual size
        U32(sec + 12, va);
        U32(sec + 16, 0x200);                               // raw size
        U32(sec + 20, raw);
        // export directory at raw: NumberOfNames (+24), AddressOfNames (+32)
        U32((int)raw + 24, (uint)exports.Length);
        U32((int)raw + 32, va + 0x40);
        var nameAt = 0x80;
        for (var i = 0; i < exports.Length; i++)
        {
            U32((int)raw + 0x40 + i * 4, va + (uint)nameAt);
            Encoding.ASCII.GetBytes(exports[i] + "\0").CopyTo(buf, (int)raw + nameAt);
            nameAt += exports[i].Length + 1;
        }
        return buf;
    }

    private string Vst3Bundle(string name, string? moduleInfo = null)
    {
        var bundle = Path.Combine(Vst3, name + ".vst3");
        var bin = Path.Combine(bundle, "Contents", "x86_64-win");
        Directory.CreateDirectory(bin);
        File.WriteAllBytes(Path.Combine(bin, name + ".vst3"), Dll(true, "GetPluginFactory", "InitDll"));
        // a support DLL inside the bundle is part of the bundle, never a plug-in of its own
        File.WriteAllBytes(Path.Combine(bin, "helper.dll"), Dll(true, "VSTPluginMain"));
        if (moduleInfo is not null)
        {
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "Resources"));
            File.WriteAllText(Path.Combine(bundle, "Contents", "Resources", "moduleinfo.json"), moduleInfo);
        }
        return bundle;
    }

    private string Vst2Dll(string relative, bool x64 = true, params string[] exports)
    {
        var f = Path.Combine(Vst2, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, Dll(x64, exports.Length == 0 ? ["VSTPluginMain", "main"] : exports));
        return f;
    }

    private string FlEntryFile(string relative, string? pluginPath, string? fstText = null, bool utf16 = false)
    {
        var stem = Path.Combine(Db, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(stem)!);
        if (pluginPath is not null)
            File.WriteAllText(stem + ".nfo", $"ps_name={Path.GetFileName(stem)}\nps_file_name_0={pluginPath}\nps_file_bitsize_0=64\n");
        File.WriteAllBytes(stem + ".fst", fstText is null ? [1, 2, 3] : (utf16 ? Encoding.Unicode : Encoding.UTF8).GetBytes("\0\0" + fstText + "\0"));
        return stem;
    }

    [Fact]
    public void Pe_reader_finds_the_architecture_and_the_vst_entry_point()
    {
        var f = Path.Combine(_dir, "a.dll");
        File.WriteAllBytes(f, Dll(false, "VSTPluginMain"));
        var pe = PeFile.Read(f)!;
        Assert.Equal(PeMachine.X86, pe.Machine);
        Assert.True(pe.IsVstPlugin);
        File.WriteAllBytes(f, Dll(true, "DllMain", "SomethingElse"));
        pe = PeFile.Read(f)!;
        Assert.Equal(PeMachine.X64, pe.Machine);
        Assert.False(pe.IsVstPlugin);
        File.WriteAllText(f, "not a dll");
        Assert.Null(PeFile.Read(f));
    }

    [Fact]
    public void Scanner_lists_vst3_vst2_and_aax_and_nothing_else()
    {
        var serum = Vst3Bundle("Serum", """
            { "Name": "Serum", "Version": "1.3.6", "Factory Info": { "Vendor": "Xfer Records", }, // JSON5-ish
            }
            """);
        var legacy = Path.Combine(Vst3, "Old.vst3");
        File.WriteAllBytes(legacy, Dll(true, "GetPluginFactory"));
        var vst2 = Vst2Dll(Path.Combine("Vendor", "Delay.dll"));
        var vst2x86 = Vst2Dll("Chorus32.dll", x64: false);
        Vst2Dll("libsupport.dll", true, "DllMain");                       // not a plug-in
        var aax = Path.Combine(Aax, "Comp.aaxplugin");
        Directory.CreateDirectory(Path.Combine(aax, "Contents", "x64"));
        File.WriteAllBytes(Path.Combine(aax, "Contents", "x64", "Comp.aaxplugin"), Dll(true, "ACFRegisterPlugin"));

        var found = new PluginScanner(All()).Scan();

        Assert.Equal(new[] { aax, legacy, serum, vst2, vst2x86 }.Order(StringComparer.OrdinalIgnoreCase), found.Select(p => p.Path).Order(StringComparer.OrdinalIgnoreCase));
        var s = found.Single(p => p.Path == serum);
        Assert.Equal((PluginFormat.Vst3, "Serum", "Xfer Records", "1.3.6", true), (s.Format, s.Name, s.Vendor, s.Version, s.IsBundle));
        Assert.Equal(PeMachine.X64, s.Machine);
        Assert.True(s.SizeBytes > 0);
        Assert.Equal(PluginFormat.Vst3, found.Single(p => p.Path == legacy).Format);
        Assert.False(found.Single(p => p.Path == legacy).IsBundle);
        Assert.Equal(PluginFormat.Vst2, found.Single(p => p.Path == vst2).Format);
        Assert.True(found.Single(p => p.Path == vst2x86).Is32Bit);
        Assert.Equal(PluginFormat.Aax, found.Single(p => p.Path == aax).Format);
    }

    [Fact]
    public void Overlapping_folders_list_a_plugin_once()
    {
        var bundle = Vst3Bundle("Twice");
        var folders = new Folders([new(Vst3, PluginFormat.Vst3), new(_dir, PluginFormat.Vst2)], []);
        Assert.Single(new PluginScanner(folders).Scan(), p => p.Path == bundle);
    }

    [Fact]
    public void Fl_database_matches_installed_and_favorite_entries_by_path_only()
    {
        var bundle = Vst3Bundle("Serum");
        var vst2 = Vst2Dll("Serum_x64.dll");
        var installed = FlEntryFile(Path.Combine("Installed", "Generators", "VST3", "Serum"), bundle);
        var favorite = FlEntryFile(Path.Combine("Generators", "Synth", "Serum"), bundle);
        // inside the bundle, written with forward slashes and another case: still this plug-in
        var inner = FlEntryFile(Path.Combine("Generators", "Serum inner"), (bundle + "/Contents/x86_64-win/Serum.vst3").Replace('\\', '/').ToUpperInvariant());
        var otherFormat = FlEntryFile(Path.Combine("Installed", "Generators", "VST", "Serum"), vst2);              // same name, the VST2
        var lookalike = FlEntryFile(Path.Combine("Generators", "Serum FX"), bundle + "2");                          // "Serum.vst32"
        var fstOnly = FlEntryFile(Path.Combine("Effects", "Fav", "Serum preset"), null, "C:\\x\0" + bundle, utf16: true);

        var db = FlStudioDatabase.Load([Db]);
        var forBundle = db.For(bundle).Select(e => e.Stem).ToHashSet();

        Assert.Equal(new[] { installed, favorite, inner, fstOnly }.ToHashSet(), forBundle);
        Assert.DoesNotContain(otherFormat, forBundle);
        Assert.DoesNotContain(lookalike, forBundle);
        Assert.False(db.Entries.Single(e => e.Stem == installed).IsFavorite);
        Assert.True(db.Entries.Single(e => e.Stem == favorite).IsFavorite);
        Assert.Equal("Serum", db.Entries.Single(e => e.Stem == installed).Name);
        Assert.Equal([otherFormat], db.For(vst2).Select(e => e.Stem));
    }

    private sealed class DeletingRemover : IFileRemover
    {
        public List<string> Calls { get; } = [];
        public HashSet<string> Refuse { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Task RemoveAsync(IReadOnlyList<string> paths, CancellationToken ct)
        {
            foreach (var p in paths)
            {
                Calls.Add(p);
                if (Refuse.Contains(p)) continue;
                if (Directory.Exists(p)) Directory.Delete(p, true);
                else if (File.Exists(p)) File.Delete(p);
            }
            return Task.CompletedTask;
        }
    }

    private sealed class Locks(params LockingApp[] apps) : ILockInspector
    {
        public IReadOnlyList<LockingApp> FindLockers(IReadOnlyList<string> files) => files.Count > 0 ? apps : [];
    }

    [Fact]
    public async Task Deleting_a_plugin_removes_it_and_exactly_its_fl_studio_entries()
    {
        var bundle = Vst3Bundle("Serum");
        var vst2 = Vst2Dll("Serum_x64.dll");
        var installed = FlEntryFile(Path.Combine("Installed", "Generators", "VST3", "Serum"), bundle);
        File.WriteAllBytes(installed + ".png", [0x89]);
        var favorite = FlEntryFile(Path.Combine("Generators", "Synth", "Serum"), bundle);
        var keep = FlEntryFile(Path.Combine("Installed", "Generators", "VST", "Serum"), vst2);

        var plugins = new PluginScanner(All()).Scan();
        var db = FlStudioDatabase.Load([Db]);
        var plan = PluginRemovalService.Plan([plugins.Single(p => p.Path == bundle)], db);
        Assert.Equal((1, 1), (plan.InstalledEntryCount, plan.FavoriteCount));

        var result = await new PluginRemovalService(new DeletingRemover(), new Locks(), Log.Null).ExecuteAsync(plan);

        Assert.Single(result.Removed);
        Assert.Empty(result.Failed);
        Assert.Equal(2, result.FlEntriesRemoved);
        Assert.False(Directory.Exists(bundle));
        foreach (var ext in new[] { ".nfo", ".fst", ".png" })
        {
            Assert.False(File.Exists(installed + ext), installed + ext);
            Assert.False(File.Exists(favorite + ext), favorite + ext);
        }
        Assert.True(File.Exists(vst2));
        Assert.True(File.Exists(keep + ".nfo") && File.Exists(keep + ".fst"));
    }

    [Fact]
    public async Task A_plugin_in_use_is_not_touched()
    {
        var bundle = Vst3Bundle("Busy");
        var entry = FlEntryFile(Path.Combine("Installed", "Effects", "VST3", "Busy"), bundle);
        var plan = PluginRemovalService.Plan(new PluginScanner(All()).Scan(), FlStudioDatabase.Load([Db]));
        var remover = new DeletingRemover();

        var result = await new PluginRemovalService(remover, new Locks(new LockingApp(42, "FL Studio")), Log.Null).ExecuteAsync(plan);

        Assert.True(result.BlockedByLockers);
        Assert.Empty(remover.Calls);
        Assert.True(Directory.Exists(bundle));
        Assert.True(File.Exists(entry + ".nfo"));
    }

    [Fact]
    public async Task Fl_entries_stay_when_the_plugin_could_not_be_deleted()
    {
        var dll = Vst2Dll("Stuck.dll");
        var entry = FlEntryFile(Path.Combine("Installed", "Effects", "VST", "Stuck"), dll);
        var plan = PluginRemovalService.Plan(new PluginScanner(All()).Scan(), FlStudioDatabase.Load([Db]));
        var remover = new DeletingRemover();
        remover.Refuse.Add(dll);

        var result = await new PluginRemovalService(remover, new Locks(), Log.Null).ExecuteAsync(plan);

        Assert.Empty(result.Removed);
        Assert.Single(result.Failed);
        Assert.Equal(0, result.FlEntriesRemoved);
        Assert.True(File.Exists(entry + ".nfo"));
    }

    [Fact]
    public async Task Only_paths_inside_a_plugin_folder_are_ever_deleted()
    {
        var outside = Path.Combine(_dir, "Documents");
        Directory.CreateDirectory(outside);
        var forged = new InstalledPlugin(outside, PluginFormat.Vst3, "x", null, null, true, 0, Vst3, PeMachine.X64);
        var rootItself = new InstalledPlugin(Vst3, PluginFormat.Vst3, "x", null, null, true, 0, Vst3, PeMachine.X64);
        var remover = new DeletingRemover();

        var result = await new PluginRemovalService(remover, new Locks(), Log.Null)
            .ExecuteAsync(PluginRemovalService.Plan([forged, rootItself], FlStudioDatabase.Empty));

        Assert.Equal(2, result.Failed.Count);
        Assert.Empty(remover.Calls);
        Assert.True(Directory.Exists(outside));
    }
}
