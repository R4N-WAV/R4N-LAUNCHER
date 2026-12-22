using System.Reflection;

namespace R4N.Launcher.Core.Versioning;

/// <summary>The launcher's own version. The numeric file and assembly versions cannot carry "-beta.1", so the build
/// writes the full semantic version as assembly metadata; nothing falls back to the numbers, because that would turn a
/// beta into the stable release of the same number.</summary>
public static class LauncherVersion
{
    public const string Key = "LauncherSemVer";

    public static SemVersion Read(Assembly a)
    {
        var text = a.GetCustomAttributes<AssemblyMetadataAttribute>().Where(m => m.Key == Key).Select(m => m.Value).ToList();
        if (text.Count != 1 || !SemVersion.TryParse(text[0], out var v))
            throw new InvalidOperationException($"this build carries no valid {Key}");
        return v;
    }
}
