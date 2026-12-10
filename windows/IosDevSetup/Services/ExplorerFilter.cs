namespace IosDevSetup.Services;

/// <summary>
/// What the explorer leaves out: build output and tool folders, large, generated and noisy while building.
/// </summary>
public static class ExplorerFilter
{
    // Wherever they are: build output and metadata, a package nested in the project's included.
    private static readonly HashSet<string> Everywhere = new(StringComparer.OrdinalIgnoreCase)
    {
        ".build", ".swiftpm", ".git", ".DS_Store",
    };

    // In the project folder only: xtool's output and other tools' folders. Deeper down, a folder with one
    // of these names is the user's own (Sources/App/Packages).
    private static readonly HashSet<string> AtProjectRoot = new(StringComparer.OrdinalIgnoreCase)
    {
        "xtool", ".bsp", "DerivedData", "Packages",
    };

    /// <summary>True when a file or folder of this name is left out; <paramref name="atRoot"/> when it is
    /// directly in the project folder.</summary>
    public static bool IsHidden(string name, bool atRoot) =>
        Everywhere.Contains(name) || atRoot && AtProjectRoot.Contains(name);

    /// <summary>True when a path relative to the project folder is, or is under, something left out.</summary>
    public static bool IsHiddenPath(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
            if (IsHidden(parts[i], atRoot: i == 0)) return true;
        return false;
    }
}
