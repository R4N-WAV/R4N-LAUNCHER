using System.Globalization;
using System.Text.RegularExpressions;

namespace R4N.Launcher.Core.Versioning;

/// <summary>Semantic version 2.0.0 (https://semver.org): numeric comparison, pre-releases below releases,
/// build metadata ignored for ordering.</summary>
public sealed partial class SemVersion : IComparable<SemVersion>, IEquatable<SemVersion>
{
    [GeneratedRegex(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$")]
    private static partial Regex Pattern();

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string? Prerelease { get; }
    public string? Build { get; }
    public bool IsPrerelease => Prerelease is not null;

    private SemVersion(int major, int minor, int patch, string? pre, string? build)
    {
        Major = major; Minor = minor; Patch = patch; Prerelease = pre; Build = build;
    }

    public static bool TryParse(string? text, out SemVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 128) return false;
        var m = Pattern().Match(text.Trim());
        if (!m.Success) return false;
        if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var a) ||
            !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var b) ||
            !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var c))
            return false;
        var pre = m.Groups[4].Success ? m.Groups[4].Value : null;
        if (pre is not null && pre.Split('.').Any(p => p.Length > 1 && p[0] == '0' && p.All(char.IsAsciiDigit)))
            return false; // numeric identifiers must not have leading zeros
        version = new SemVersion(a, b, c, pre, m.Groups[5].Success ? m.Groups[5].Value : null);
        return true;
    }

    public static SemVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a semantic version");

    /// <summary>Lenient parse for versions found on disk or in the registry ("1.0", "1.0.0.0", "v1.2.3").</summary>
    public static SemVersion? ParseLoose(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().TrimStart('v', 'V');
        if (TryParse(t, out var v)) return v;
        var parts = t.Split('.');
        if (parts.Length is >= 2 and <= 4 && parts.All(p => p.Length is > 0 and <= 9 && p.All(char.IsAsciiDigit)))
        {
            var n = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            if (parts.Length == 4 && n[3] != 0) return null; // a fourth component we cannot represent
            return new SemVersion(n[0], n[1], parts.Length > 2 ? n[2] : 0, null, null);
        }
        return null;
    }

    public int CompareTo(SemVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (Prerelease is null) return other.Prerelease is null ? 0 : 1;
        if (other.Prerelease is null) return -1;
        var x = Prerelease.Split('.');
        var y = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var xn = x[i].All(char.IsAsciiDigit);
            var yn = y[i].All(char.IsAsciiDigit);
            if (xn && yn)
            {
                // compare as numbers of any length without overflow
                var xs = x[i].TrimStart('0'); var ys = y[i].TrimStart('0');
                c = xs.Length != ys.Length ? xs.Length.CompareTo(ys.Length) : string.CompareOrdinal(xs, ys);
            }
            else if (xn) c = -1;
            else if (yn) c = 1;
            else c = string.CompareOrdinal(x[i], y[i]);
            if (c != 0) return c;
        }
        return x.Length.CompareTo(y.Length);
    }

    public bool Equals(SemVersion? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SemVersion v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, Prerelease);
    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (Prerelease is null ? "" : "-" + Prerelease) + (Build is null ? "" : "+" + Build);

    public static bool operator ==(SemVersion? a, SemVersion? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(SemVersion? a, SemVersion? b) => !(a == b);
    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;
}
