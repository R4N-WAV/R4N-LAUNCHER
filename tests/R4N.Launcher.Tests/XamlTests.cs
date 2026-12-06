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

    /// <summary>1.0.1's tab template left the selected-content host unnamed, so UI Automation (screen readers, the
    /// CI's UI checks) saw the tabs but nothing inside them.</summary>
    [Fact]
    public void Tab_template_exposes_its_content_to_ui_automation()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir(), "Theme", "Theme.xaml"));
        Assert.Contains("x:Name=\"PART_SelectedContentHost\" ContentSource=\"SelectedContent\"", theme);
    }
}
