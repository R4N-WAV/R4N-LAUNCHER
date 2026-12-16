using R4N.Launcher.Core.Util;
using Xunit;

namespace R4N.Launcher.Tests;

/// <summary>The one-time move of an R4N Launcher's data to the 4 Audio vendor folder.</summary>
public class AppPathsTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "apppaths-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    [Fact]
    public void Legacy_data_moves_to_the_4_Audio_folder_once_and_the_empty_R4N_folder_goes()
    {
        var legacy = Path.Combine(_tmp, "R4N", "Launcher");
        var current = Path.Combine(_tmp, "4 Audio", "Launcher");
        Directory.CreateDirectory(Path.Combine(legacy, "logs"));
        File.WriteAllText(Path.Combine(legacy, "prompts.db"), "prompts");

        Assert.Equal(current, AppPaths.MoveFromR4N(current, legacy));
        Assert.Equal("prompts", File.ReadAllText(Path.Combine(current, "prompts.db")));
        Assert.True(Directory.Exists(Path.Combine(current, "logs")));
        Assert.False(Directory.Exists(legacy));
        Assert.False(Directory.Exists(Path.Combine(_tmp, "R4N")));
    }

    [Fact]
    public void Existing_4_Audio_data_is_never_overwritten()
    {
        var legacy = Path.Combine(_tmp, "R4N", "Launcher");
        var current = Path.Combine(_tmp, "4 Audio", "Launcher");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(current);
        File.WriteAllText(Path.Combine(legacy, "prompts.db"), "old");
        File.WriteAllText(Path.Combine(current, "prompts.db"), "new");

        Assert.Equal(current, AppPaths.MoveFromR4N(current, legacy));
        Assert.Equal("new", File.ReadAllText(Path.Combine(current, "prompts.db")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(legacy, "prompts.db")));
    }

    [Fact]
    public void A_fresh_install_gets_the_4_Audio_folder()
    {
        var current = Path.Combine(_tmp, "4 Audio", "Launcher");
        Assert.Equal(current, AppPaths.MoveFromR4N(current, Path.Combine(_tmp, "R4N", "Launcher")));
    }

    [Fact]
    public void The_R4N_parent_stays_when_other_R4N_data_is_in_it()
    {
        var legacy = Path.Combine(_tmp, "R4N", "Launcher");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(Path.Combine(_tmp, "R4N", "Cry"));
        AppPaths.MoveFromR4N(Path.Combine(_tmp, "4 Audio", "Launcher"), legacy);
        Assert.True(Directory.Exists(Path.Combine(_tmp, "R4N", "Cry")));
    }
}
