using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>Reads and edits the xtool project files.</summary>
public static partial class ProjectFiles
{
    [GeneratedRegex(@"^(\s*bundleID:\s*)(\S*)(.*)$")]
    private static partial Regex BundleLineRegex();

    [GeneratedRegex(@"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex BundleIdRegex();

    [GeneratedRegex(@"name:\s*""([^""]+)""")]
    private static partial Regex PackageNameRegex();

    public static bool IsValidBundleId(string value) => BundleIdRegex().IsMatch(value);

    /// <summary>The package name in Package.swift (xtool's product and the app's process name), or null.</summary>
    public static string? ReadProductName(string projectPath)
    {
        try
        {
            var package = Path.Combine(projectPath, "Package.swift");
            if (!File.Exists(package)) return null;
            var match = PackageNameRegex().Match(File.ReadAllText(package));
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string? ReadBundleId(string projectPath)
    {
        var yml = Path.Combine(projectPath, "xtool.yml");
        if (!File.Exists(yml)) return null;
        foreach (var line in File.ReadLines(yml))
        {
            var m = BundleLineRegex().Match(line);
            if (m.Success && m.Groups[2].Value.Length > 0) return m.Groups[2].Value;
        }
        return null;
    }

    /// <summary>Sets bundleID in xtool.yml, keeping every other line.</summary>
    public static void WriteBundleId(string projectPath, string bundleId)
    {
        var yml = Path.Combine(projectPath, "xtool.yml");
        var lines = File.Exists(yml) ? File.ReadAllLines(yml).ToList() : ["version: 1"];
        var replaced = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var m = BundleLineRegex().Match(lines[i]);
            if (!m.Success) continue;
            lines[i] = m.Groups[1].Value + bundleId + m.Groups[3].Value;
            replaced = true;
            break;
        }
        if (!replaced) lines.Add("bundleID: " + bundleId);
        File.WriteAllText(yml, string.Join("\n", lines) + "\n");
    }
}
