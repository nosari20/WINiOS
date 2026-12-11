using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// The checks and steps of a new project, in a new folder (File > New project, the `new` command) or
/// in a folder that is almost empty, such as a fresh clone (the dialog's "In this folder", `init`).
/// The dialog and the commands use these same checks.
/// </summary>
public static partial class ProjectInit
{
    public const int MaxNameLength = 60;

    /// <summary>The templates: xtool's SwiftUI app, or the same plus a tested Core library.</summary>
    public static readonly IReadOnlyList<string> Templates = ["app", "tests"];

    public const string BundleIdOption = "--bundle-id", InOption = "--in", NameOption = "--name",
        TemplateOption = "--template", GitOption = "--git";

    /// <summary>Why xtool (and Swift, as a module name) won't take this project name; null when it will.</summary>
    public static string? NameError(string name) =>
        name.Length is > 0 and <= MaxNameLength && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? null
            : $"The name must start with a letter and use only letters, digits and _, {MaxNameLength} at most (it becomes the Swift module).";

    /// <summary>A bundle ID iOS accepts: letters, digits and -, in two parts or more separated by dots.</summary>
    public static bool IsValidBundleId(string id) => BundleIdRegex().IsMatch(id);

    /// <summary>Why this bundle ID won't do; null when it will. com.example.* is xtool's placeholder.</summary>
    public static string? BundleIdError(string id) =>
        !IsValidBundleId(id) ? "A bundle ID looks like com.yourname.myapp: letters, digits, - and dots."
        : id.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase) ? "Use your own bundle ID: com.example is taken by everyone."
        : null;

    /// <summary>A folder's name made a project name: invalid characters and leading non-letters dropped,
    /// <see cref="MaxNameLength"/> at most. Null when nothing is left.</summary>
    public static string? NameFromFolder(string folderName)
    {
        var kept = new string([.. folderName.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_')]).TrimStart('_', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return kept.Length == 0 ? null : kept[..Math.Min(kept.Length, MaxNameLength)];
    }

    // What a fresh repository holds (GitHub's README, license, .gitignore, workflows...).
    private static readonly string[] FreshCloneNames = [".git", ".gitignore", ".gitattributes", ".github", ".vscode", "docs"];
    private static readonly string[] FreshClonePrefixes = ["README", "LICENSE"];

    /// <summary>The entries of a folder that keep it from becoming a project in place: all but those of a
    /// fresh clone (.git, README*, LICENSE*, .gitignore, .gitattributes, .github, .vscode, docs), any case.
    /// Package.swift and xtool.yml always block (it is a package or a project already).</summary>
    public static IReadOnlyList<string> BlockingEntries(IEnumerable<string> entryNames) =>
        [.. entryNames.Where(name =>
            !FreshCloneNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !FreshClonePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>What to say about a folder that has <paramref name="blocking"/> entries (a few named).</summary>
    public static string BlockingMessage(IReadOnlyList<string> blocking, int shown = 5) =>
        "init works on an empty folder or a fresh clone; this one also has " +
        string.Join(", ", blocking.Take(shown)) + (blocking.Count > shown ? $" and {blocking.Count - shown} more" : "") + ".";

    /// <summary>A .gitignore with the template's lines appended when missing: the existing text and its
    /// line endings are kept; without an existing file, the template.</summary>
    public static string MergeGitignore(string? existing, string template)
    {
        if (string.IsNullOrEmpty(existing)) return template;
        var newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var present = existing.Split('\n').Select(line => line.Trim()).ToHashSet(StringComparer.Ordinal);
        var missing = template.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Trim().Length > 0 && !present.Contains(line.Trim())).ToList();
        if (missing.Count == 0) return existing;
        var merged = new StringBuilder(existing);
        if (!existing.EndsWith('\n')) merged.Append(newline);
        foreach (var line in missing) merged.Append(line).Append(newline);
        return merged.ToString();
    }

    /// <summary>Why a `new` or `init` request can't run, from its values alone; null when it can. The
    /// command line checks before starting the window, and the window checks again (the pipe takes any
    /// request).</summary>
    public static string? RequestError(AgentRequest request)
    {
        if (request.Command == "new" && request.Positional.Count != 1) return "new takes 1 argument, the project's name.";
        if (request.Command == "init" && request.Positional.Count != 0) return "init takes no argument (--name gives the name).";
        if (request.Value(BundleIdOption) is not { } bundleId)
            return $"Give {BundleIdOption} com.<you>.<name>: ask the user for their own prefix (com.<you>).";
        if (BundleIdError(bundleId) is { } bad) return bad;
        if (request.Value(TemplateOption) is { } template && !Templates.Contains(template))
            return $"Unknown value for {TemplateOption}: {template} ({string.Join(" or ", Templates)}).";
        var name = request.Command == "new" ? request.Positional[0] : request.Value(NameOption);
        return name != null ? NameError(name) : null;
    }

    /// <summary>What's missing to run xtool new (as the Environment checklist names it); null when ready.</summary>
    public static string? EnvironmentProblem(bool wslAvailable, bool distroPresent, string distro, string? xtool) =>
        !wslAvailable ? "WSL isn't installed (Environment)."
        : !distroPresent ? $"{distro} isn't installed in WSL (Environment)."
        : xtool == null ? "xtool isn't installed (Environment > Build tools)."
        : null;

    [GeneratedRegex(@"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex BundleIdRegex();
}
