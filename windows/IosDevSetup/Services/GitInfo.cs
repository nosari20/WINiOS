namespace IosDevSetup.Services;

/// <summary>The project's git branch, for the status bar.</summary>
/// <remarks>
/// Read from the repository's files, never by running git: the project is read as soon as it's opened,
/// before the user chose to build (and so run) anything from it, and a repository's own config can make
/// even "git status" run commands (core.fsmonitor, filter drivers, includes, a bare repository or
/// commondir elsewhere with its own config). Reading HEAD runs nothing.
/// </remarks>
public static class GitInfo
{
    /// <summary>The branch name (or the short commit when detached), or null outside a git repository.</summary>
    public static Task<string?> ReadBranchAsync(string folder) => Task.Run(() => ReadBranch(folder));

    private static string? ReadBranch(string folder)
    {
        try
        {
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            {
                var git = Path.Combine(dir.FullName, ".git");
                if (!LocalPath.IsSafe(git)) return null;  // a link to another computer's share
                if (Directory.Exists(git)) return ReadHead(git);
                // Worktrees and submodules: ".git" is a file "gitdir: <path>".
                if (File.Exists(git))
                {
                    var line = File.ReadLines(git).FirstOrDefault()?.Trim() ?? "";
                    if (!line.StartsWith("gitdir:", StringComparison.Ordinal)) return null;
                    var target = line[7..].Trim();
                    if (target.StartsWith(@"\\", StringComparison.Ordinal) || target.StartsWith("//", StringComparison.Ordinal)) return null;
                    var gitDir = Path.GetFullPath(Path.Combine(dir.FullName, target));
                    return LocalPath.IsSafe(Path.Combine(gitDir, "HEAD")) ? ReadHead(gitDir) : null;
                }
            }
        }
        catch
        {
            // unreadable: no branch shown
        }
        return null;
    }

    private static string? ReadHead(string gitDir)
    {
        var head = Path.Combine(gitDir, "HEAD");
        if (!File.Exists(head)) return null;
        var text = File.ReadAllText(head).Trim();
        if (text.StartsWith("ref: refs/heads/", StringComparison.Ordinal)) return text[16..];
        return text.Length >= 7 && text.All(Uri.IsHexDigit) ? text[..7] : null;
    }
}
