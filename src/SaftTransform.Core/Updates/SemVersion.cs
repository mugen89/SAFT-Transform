using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace SaftTransform.Core.Updates;

/// <summary>
/// A semantic version such as 1.1.0 or 1.1.0-beta.2, ordered by the SemVer 2.0 rules: 1.1.0-beta.2 &lt;
/// 1.1.0-beta.10 &lt; 1.1.0-rc.1 &lt; 1.1.0. A leading "v" (release tags) and build metadata ("+commit", added to
/// the assembly's informational version) are ignored, so tags and the running version compare directly.
/// </summary>
public sealed class SemVersion : IComparable<SemVersion>, IEquatable<SemVersion>
{
    private static readonly SemVersion Zero = new(0, 0, 0, Array.Empty<string>());

    private SemVersion(int major, int minor, int patch, string[] prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>The dot-separated pre-release identifiers ("beta", "2"); empty for a release.</summary>
    public IReadOnlyList<string> Prerelease { get; }

    public bool IsPrerelease => Prerelease.Count > 0;

    /// <summary>The version of this build. All projects share it (Directory.Build.props), so it is the program's version.</summary>
    public static SemVersion Current { get; } = Of(typeof(SemVersion).Assembly);

    public static SemVersion Of(Assembly assembly) =>
        TryParse(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out var v) ? v
        : TryParse(assembly.GetName().Version?.ToString(3), out v) ? v
        : Zero;

    public static SemVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a version (1.2.3 or 1.2.3-beta.1).");

    public static bool TryParse(string? text, [NotNullWhen(true)] out SemVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s[0] is 'v' or 'V') s = s[1..];
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        var dash = s.IndexOf('-');
        var core = (dash >= 0 ? s[..dash] : s).Split('.');
        var pre = dash >= 0 ? s[(dash + 1)..].Split('.') : Array.Empty<string>();
        if (core.Length != 3 || !Number(core[0], out var major) || !Number(core[1], out var minor) || !Number(core[2], out var patch))
            return false;
        if (pre.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) return false;
        version = new SemVersion(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(SemVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return Math.Sign(c);

        // A release ranks above its pre-releases.
        if (!IsPrerelease || !other.IsPrerelease) return other.IsPrerelease.CompareTo(IsPrerelease);
        for (var i = 0; i < Math.Min(Prerelease.Count, other.Prerelease.Count); i++)
        {
            var a = Prerelease[i];
            var b = other.Prerelease[i];
            bool an = a.All(char.IsAsciiDigit), bn = b.All(char.IsAsciiDigit);
            c = an && bn ? CompareNumbers(a, b) : an ? -1 : bn ? 1 : string.CompareOrdinal(a, b);
            if (c != 0) return Math.Sign(c);
        }
        return Prerelease.Count.CompareTo(other.Prerelease.Count);
    }

    public bool Equals(SemVersion? other) => other is not null && CompareTo(other) == 0;

    public override bool Equals(object? obj) => Equals(obj as SemVersion);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (IsPrerelease ? "-" + string.Join('.', Prerelease) : "");

    private static bool Number(string s, out int value) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>Compares digit strings of any length by value.</summary>
    private static int CompareNumbers(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }
}
