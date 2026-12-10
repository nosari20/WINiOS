namespace IosDevSetup.Services;

/// <summary>The project's git branch and how many files changed, for the status bar.</summary>
public static class GitInfo
{
    private static bool? _gitOnPath;

    /// <summary>(branch, changed files), or null when the folder isn't in a git repository.
    /// Uses git for Windows when installed and the repository's config is safe to run it on;
    /// otherwise reads .git/HEAD (branch only).</summary>
    /// <remarks>
    /// The project is read as soon as it's opened, before the user chose to build (and so run) anything
    /// from it. A repository's own config can make "git status" run commands (core.fsmonitor, clean
    /// filters, or config pulled in by include). fsmonitor is turned off on the command line; when the
    /// repository's config has filters or includes, git isn't run at all.
    /// </remarks>
    public static async Task<(string Branch, int? Changed)?> ReadAsync(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        if (FindGitDir(folder) is not { } gitDir) return null;
        if (_gitOnPath != false && IsSafeToRun(gitDir))
        {
            try
            {
                var result = await ProcessRunner.CaptureAsync("git",
                    ["-c", "core.fsmonitor=false", "--no-optional-locks", "-C", folder,
                     "status", "--porcelain=v1", "--branch", "--ignore-submodules=all"],
                    TimeSpan.FromSeconds(5));
                _gitOnPath = true;
                if (result.ExitCode != 0) return null;
                var lines = result.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("## ", StringComparison.Ordinal)) return null;
                var head = lines[0][3..];
                var branch = head.StartsWith("No commits yet on ", StringComparison.Ordinal) ? head[18..]
                    : head.Split("...", 2)[0].Split(' ', 2)[0];
                return (branch, lines.Length - 1);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                _gitOnPath = false;  // git isn't installed on Windows
            }
            catch
            {
                return null;
            }
        }
        return ReadHead(gitDir) is { } name ? (name, null) : null;
    }

    /// <summary>The .git folder of the repository holding <paramref name="folder"/>. Null when there's
    /// none, or when .git is a file (worktree or submodule: its config lives elsewhere).</summary>
    private static string? FindGitDir(string folder)
    {
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
        {
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git)) return git;
            if (File.Exists(git)) return null;
        }
        return null;
    }

    /// <summary>False when the repository's own config defines filters, fsmonitor or includes other config.</summary>
    private static bool IsSafeToRun(string gitDir)
    {
        try
        {
            foreach (var name in new[] { "config", "config.worktree" })
            {
                var path = Path.Combine(gitDir, name);
                if (!File.Exists(path)) continue;
                var text = File.ReadAllText(path);
                if (text.Contains("filter", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("include", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("fsmonitor", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadHead(string gitDir)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
            return text.StartsWith("ref: refs/heads/", StringComparison.Ordinal) ? text[16..] : text[..Math.Min(7, text.Length)];
        }
        catch { return null; }
    }
}
