using System.Globalization;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>How a package dependency's version is chosen.</summary>
public enum RequirementKind { UpToNextMajor, UpToNextMinor, Exact, Range, ClosedRange, Branch, Revision, Local, Unknown }

/// <summary>A dependency requirement: a version (or branch, revision) and, for ranges, the upper bound.</summary>
public sealed record PackageRequirement(RequirementKind Kind, string? Value = null, string? UpperBound = null)
{
    public override string ToString() => Kind switch
    {
        RequirementKind.UpToNextMajor => $"Up to next major from {Value}",
        RequirementKind.UpToNextMinor => $"Up to next minor from {Value}",
        RequirementKind.Exact => $"Exactly {Value}",
        RequirementKind.Range => $"{Value} ..< {UpperBound}",
        RequirementKind.ClosedRange => $"{Value} ... {UpperBound}",
        RequirementKind.Branch => $"Branch {Value}",
        RequirementKind.Revision => $"Revision {Value}",
        RequirementKind.Local => "Local package",
        _ => Value ?? "Unknown",
    };
}

/// <summary>A .package(...) entry of Package.swift. One of Url, Path and RegistryId is set.</summary>
public sealed record PackageDependency(string? Url, string? Path, string? RegistryId, string? Name, PackageRequirement Requirement, int Line)
{
    public string Location => Url ?? Path ?? RegistryId ?? "";

    /// <summary>SwiftPM's identity (as in Package.resolved): the last path component, lowercased, without .git.</summary>
    public string Identity => PackageManifest.IdentityFor(Location);
}

/// <summary>Result of editing Package.swift: the new text, or the original text and why it couldn't change.</summary>
public sealed record ManifestEdit(bool Succeeded, string Text, string? Error);

/// <summary>
/// What the settings need from Package.swift, read with regular expressions (comments are ignored,
/// nothing is evaluated): a manifest that computes these values reads as if they were absent.
/// </summary>
public sealed partial class PackageManifest
{
    /// <summary>The iOS version xtool uses when Package.swift declares none (Planner.swift).</summary>
    public const string XtoolDefaultIosDeploymentTarget = "13.0";

    /// <summary>Package name (xtool's default product and the app's process name).</summary>
    public string? Name { get; private init; }

    /// <summary>From the "// swift-tools-version:" line, like "6.0".</summary>
    public string? ToolsVersion { get; private init; }

    /// <summary>The iOS deployment target, like "17.0" (.v17) or "16.4"; null when there is no .iOS platform.</summary>
    public string? IosDeploymentTarget { get; private init; }

    /// <summary>How many .iOS(...) entries there are (several, in #if blocks, can't be edited).</summary>
    public int IosPlatformCount { get; private init; }

    /// <summary>Names of the .library products (xtool builds the app and its extensions from them).</summary>
    public IReadOnlyList<string> Libraries { get; private init; } = [];

    public IReadOnlyList<PackageDependency> Dependencies { get; private init; } = [];

    [GeneratedRegex(@"^\uFEFF?\s*//\s*swift-tools-version\s*:\s*(?<v>\d+(?:\.\d+){0,2})", RegexOptions.IgnoreCase)]
    private static partial Regex ToolsVersionRegex();

    [GeneratedRegex(@"\bPackage\s*\(\s*name\s*:\s*""(?<name>(?:[^""\\\n]|\\.)*)""")]
    private static partial Regex PackageNameRegex();

    [GeneratedRegex(@"\bname\s*:\s*""(?<name>(?:[^""\\\n]|\\.)*)""")]
    private static partial Regex AnyNameRegex();

    [GeneratedRegex(@"\.iOS\s*\(")]
    private static partial Regex IosCallRegex();

    [GeneratedRegex(@"\.iOS\s*\(\s*(?<arg>\.v(?<major>\d+)(?:_(?<minor>\d+))?(?:_(?<patch>\d+))?|""(?<text>[^""\n]*)"")\s*\)")]
    private static partial Regex IosEntryRegex();

    [GeneratedRegex(@"\.library\s*\(\s*name\s*:\s*""(?<name>[^""\n]*)""")]
    private static partial Regex LibraryRegex();

    [GeneratedRegex(@"\.package\s*\(")]
    private static partial Regex PackageCallRegex();

    [GeneratedRegex(@"\burl\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex UrlArgRegex();

    [GeneratedRegex(@"\bpath\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex PathArgRegex();

    [GeneratedRegex(@"\bid\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex IdArgRegex();

    [GeneratedRegex(@"\.upToNextMajor\s*\(\s*from\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex UpToNextMajorRegex();

    [GeneratedRegex(@"\.upToNextMinor\s*\(\s*from\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex UpToNextMinorRegex();

    [GeneratedRegex(@"""(?<lo>[^""\s,]*)""\s*\.\.<\s*""(?<hi>[^""\s,]*)""")]
    private static partial Regex RangeRegex();

    [GeneratedRegex(@"""(?<lo>[^""\s,]*)""\s*\.\.\.\s*""(?<hi>[^""\s,]*)""")]
    private static partial Regex ClosedRangeRegex();

    [GeneratedRegex(@"(?:\bexact\s*:|\.exact\s*\()\s*""(?<v>[^""\n]*)""")]
    private static partial Regex ExactRegex();

    [GeneratedRegex(@"(?:\bbranch\s*:|\.branch\s*\()\s*""(?<v>[^""\n]*)""")]
    private static partial Regex BranchRegex();

    [GeneratedRegex(@"(?:\brevision\s*:|\.revision\s*\()\s*""(?<v>[^""\n]*)""")]
    private static partial Regex RevisionRegex();

    [GeneratedRegex(@"\bfrom\s*:\s*""(?<v>[^""\n]*)""")]
    private static partial Regex FromRegex();

    [GeneratedRegex(@"^\d{1,4}(?:\.\d{1,4}){0,2}$")]
    private static partial Regex VersionRegex();

    public static PackageManifest Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var code = MaskComments(text);
        var name = PackageNameRegex().Match(code) is { Success: true } p ? p : AnyNameRegex().Match(code);
        var tools = ToolsVersionRegex().Match(FirstLine(text));
        var ios = IosEntryRegex().Match(code);
        return new PackageManifest
        {
            Name = name.Success ? name.Groups["name"].Value : null,
            ToolsVersion = tools.Success ? tools.Groups["v"].Value : null,
            IosDeploymentTarget = ios.Success ? IosVersion(ios) : null,
            IosPlatformCount = IosCallRegex().Count(code),
            Libraries = LibraryRegex().Matches(code).Select(m => m.Groups["name"].Value).ToList(),
            Dependencies = ReadDependencies(text, code),
        };
    }

    /// <summary>
    /// Changes the version in the single .iOS(...) platform entry, keeping the rest of the text. Writes
    /// .vN when the entry used that form and the tools version has the case, else a "N.N" string.
    /// Fails (with the reason) when there is no entry, more than one, or it isn't a literal version.
    /// </summary>
    public static ManifestEdit SetIosDeploymentTarget(string text, string version)
    {
        ArgumentNullException.ThrowIfNull(text);
        version = version?.Trim() ?? "";
        if (!VersionRegex().IsMatch(version))
            return new(false, text, $"\"{version}\" isn't a version like 17.0.");
        var code = MaskComments(text);
        switch (IosCallRegex().Count(code))
        {
            case 0: return new(false, text, "Package.swift has no .iOS(...) platform to change.");
            case > 1: return new(false, text, "Package.swift has more than one .iOS(...) platform; change it in the editor.");
        }
        var m = IosEntryRegex().Match(code);
        if (!m.Success)
            return new(false, text, "The .iOS(...) platform isn't a plain version (like .v17 or \"17.0\"); change it in the editor.");

        var parts = version.Split('.').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var wholeMajor = parts.Skip(1).All(n => n == 0);
        var tools = ToolsVersionRegex().Match(FirstLine(text));
        var replacement = m.Groups["major"].Success && wholeMajor && HasEnumCase(parts[0], tools.Success ? tools.Groups["v"].Value : null)
            ? ".v" + parts[0].ToString(CultureInfo.InvariantCulture)
            : "\"" + (parts.Length == 1 ? version + ".0" : version) + "\"";
        var arg = m.Groups["arg"];
        return new(true, text[..arg.Index] + replacement + text[(arg.Index + arg.Length)..], null);
    }

    /// <summary>SwiftPM's identity for a URL, path or registry ID.</summary>
    public static string IdentityFor(string location)
    {
        var s = location.Trim().TrimEnd('/', '\\');
        var cut = Math.Max(s.LastIndexOfAny(['/', '\\']), s.LastIndexOf(':'));
        var name = cut >= 0 ? s[(cut + 1)..] : s;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }

    // iOS cases of SupportedPlatform.IOSVersion and the tools version that added them.
    private static readonly (int Major, int Tools)[] IosEnumCases =
        [(12, 500), (13, 501), (14, 503), (15, 505), (16, 507), (17, 509), (18, 600)];

    private static bool HasEnumCase(int major, string? toolsVersion)
    {
        if (toolsVersion == null) return false;
        var t = toolsVersion.Split('.');
        var tools = int.Parse(t[0], CultureInfo.InvariantCulture) * 100 + (t.Length > 1 ? int.Parse(t[1], CultureInfo.InvariantCulture) : 0);
        return IosEnumCases.Any(c => c.Major == major && c.Tools <= tools);
    }

    private static string IosVersion(Match m)
    {
        if (!m.Groups["major"].Success) return m.Groups["text"].Value.Trim();
        var version = m.Groups["major"].Value + "." + (m.Groups["minor"].Success ? m.Groups["minor"].Value : "0");
        return m.Groups["patch"].Success ? version + "." + m.Groups["patch"].Value : version;
    }

    private static string FirstLine(string text)
    {
        var end = text.IndexOf('\n');
        return end < 0 ? text : text[..end];
    }

    private static List<PackageDependency> ReadDependencies(string text, string code)
    {
        var list = new List<PackageDependency>();
        foreach (Match m in PackageCallRegex().Matches(code))
        {
            var start = m.Index + m.Length;
            var args = code[start..ArgumentsEnd(code, start)];
            var url = UrlArgRegex().Match(args);
            var path = PathArgRegex().Match(args);
            var id = IdArgRegex().Match(args);
            var name = AnyNameRegex().Match(args);
            list.Add(new PackageDependency(
                url.Success ? url.Groups["v"].Value : null,
                path.Success ? path.Groups["v"].Value : null,
                id.Success ? id.Groups["v"].Value : null,
                name.Success ? name.Groups["name"].Value : null,
                ReadRequirement(args, path.Success),
                text.AsSpan(0, m.Index).Count('\n') + 1));
        }
        return list;
    }

    private static PackageRequirement ReadRequirement(string args, bool isLocal)
    {
        Match m;
        if ((m = UpToNextMajorRegex().Match(args)).Success) return new(RequirementKind.UpToNextMajor, m.Groups["v"].Value);
        if ((m = UpToNextMinorRegex().Match(args)).Success) return new(RequirementKind.UpToNextMinor, m.Groups["v"].Value);
        if ((m = RangeRegex().Match(args)).Success) return new(RequirementKind.Range, m.Groups["lo"].Value, m.Groups["hi"].Value);
        if ((m = ClosedRangeRegex().Match(args)).Success) return new(RequirementKind.ClosedRange, m.Groups["lo"].Value, m.Groups["hi"].Value);
        if ((m = ExactRegex().Match(args)).Success) return new(RequirementKind.Exact, m.Groups["v"].Value);
        if ((m = BranchRegex().Match(args)).Success) return new(RequirementKind.Branch, m.Groups["v"].Value);
        if ((m = RevisionRegex().Match(args)).Success) return new(RequirementKind.Revision, m.Groups["v"].Value);
        if ((m = FromRegex().Match(args)).Success) return new(RequirementKind.UpToNextMajor, m.Groups["v"].Value);
        return isLocal ? new(RequirementKind.Local) : new(RequirementKind.Unknown);
    }

    // Index of the ")" closing the call whose arguments start at start (or the end of the text).
    private static int ArgumentsEnd(string code, int start)
    {
        var depth = 1;
        for (var i = start; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '"' or '#') { i = SkipString(code, i) - 1; continue; }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }
        return code.Length;
    }

    /// <summary>The text with comments blanked out (same length and lines), string literals untouched.</summary>
    internal static string MaskComments(string s)
    {
        var chars = s.ToCharArray();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n') chars[i++] = ' ';
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                // Swift block comments nest.
                var depth = 0;
                while (i < s.Length)
                {
                    if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') { depth++; chars[i] = chars[i + 1] = ' '; i += 2; }
                    else if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/')
                    {
                        chars[i] = chars[i + 1] = ' ';
                        i += 2;
                        if (--depth == 0) break;
                    }
                    else
                    {
                        if (s[i] is not ('\n' or '\r')) chars[i] = ' ';
                        i++;
                    }
                }
            }
            else if (c is '"' or '#') i = SkipString(s, i);
            else i++;
        }
        return new string(chars);
    }

    // Index after the string literal at i ("...", """...""", #"..."#), or i + 1 when there is none.
    private static int SkipString(string s, int i)
    {
        var j = i;
        while (j < s.Length && s[j] == '#') j++;
        var hashes = j - i;
        if (j >= s.Length || s[j] != '"') return Math.Max(j, i + 1);
        var multiline = string.CompareOrdinal(s, j, "\"\"\"", 0, 3) == 0;
        var close = (multiline ? "\"\"\"" : "\"") + new string('#', hashes);
        j += multiline ? 3 : 1;
        while (j < s.Length)
        {
            if (s[j] == '\\' && hashes == 0) { j += 2; continue; }
            if (!multiline && s[j] == '\n') return j;
            if (string.CompareOrdinal(s, j, close, 0, close.Length) == 0) return j + close.Length;
            j++;
        }
        return s.Length;
    }
}
