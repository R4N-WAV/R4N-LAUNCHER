using System.Text.RegularExpressions;

namespace R4N.Launcher.Tests;

/// <summary>WPF only notices duplicate resource keys when the dictionary loads at startup (a crash before any
/// window). Catch them here, on any OS.</summary>
public class XamlTests
{
    private static string AppDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "R4N.Launcher"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "R4N.Launcher");
    }

    [Fact]
    public void Resource_keys_are_unique_per_file()
    {
        foreach (var f in Directory.EnumerateFiles(AppDir(), "*.xaml", SearchOption.AllDirectories))
        {
            var keys = Regex.Matches(File.ReadAllText(f), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            var dup = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(dup.Count == 0, $"{Path.GetFileName(f)}: duplicate keys {string.Join(", ", dup)}");
        }
    }

    [Fact]
    public void Every_static_resource_used_is_defined()
    {
        var dir = AppDir();
        var files = Directory.EnumerateFiles(dir, "*.xaml", SearchOption.AllDirectories).ToList();
        var defined = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value)).ToHashSet();
        foreach (var f in files)
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"\{StaticResource ([A-Za-z][\w.]*)\}"))
                Assert.True(defined.Contains(m.Groups[1].Value), $"{Path.GetFileName(f)} uses undefined resource {m.Groups[1].Value}");
    }

    /// <summary>1.2.0 shell: no TabControl (1.0.1's unnamed content host hid the pages from UI Automation); the rail
    /// and the Home mark are named for screen readers; caption controls are hit-test visible inside the chrome.</summary>
    [Fact]
    public void Shell_is_named_for_ui_automation_and_its_title_bar_controls_are_clickable()
    {
        var shell = File.ReadAllText(Path.Combine(AppDir(), "MainWindow.xaml"));
        Assert.DoesNotContain("<TabControl", shell);
        Assert.Contains("AutomationProperties.Name=\"4 Audio Launcher home\"", shell);
        Assert.Contains("AutomationProperties.Name=\"Navigation\"", shell);
        foreach (var name in new[] { "HomeButton", "MinButton", "MaxButton", "CloseButton" })
        {
            var at = shell.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            Assert.True(at > 0, name);
            var tag = shell[shell.LastIndexOf('<', at)..shell.IndexOf('>', at)];
            Assert.Contains("WindowChrome.IsHitTestVisibleInChrome=\"True\"", tag);
        }
    }

    /// <summary>No pink accent and no blue-black surfaces remain (owner feedback V2).</summary>
    [Fact]
    public void Theme_is_neutral()
    {
        var all = string.Join("\n", Directory.EnumerateFiles(AppDir(), "*.xaml", SearchOption.AllDirectories).Select(File.ReadAllText));
        foreach (var old in new[] { "#FF5C8A", "#FF7AA0", "#0E0F12", "#16171C", "#1E2027" })
            Assert.DoesNotContain(old, all, StringComparison.OrdinalIgnoreCase);
    }
}
