namespace IosDevSetup.Services;

/// <summary>The project's git branch and how many files changed, for the status bar.</summary>
public static class GitInfo
{
    private static bool? _gitOnPath;

    /// <summary>(branch, changed files), or null when the folder isn't in a git repository.
    /// Uses git for Windows when installed; otherwise reads .git/HEAD (branch only).</summary>
    public static async Task<(string Branch, int? Changed)?> ReadAsync(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        if (_gitOnPath != false)
        {
            try
            {
                var result = await ProcessRunner.CaptureAsync("git", ["-C", folder, "status", "--porcelain=v1", "--branch"], TimeSpan.FromSeconds(5));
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
        return ReadHead(folder) is { } name ? (name, null) : null;
    }

    private static string? ReadHead(string folder)
    {
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
        {
            var head = Path.Combine(dir.FullName, ".git", "HEAD");
            if (!File.Exists(head)) continue;
            try
            {
                var text = File.ReadAllText(head).Trim();
                return text.StartsWith("ref: refs/heads/", StringComparison.Ordinal) ? text[16..] : text[..Math.Min(7, text.Length)];
            }
            catch { return null; }
        }
        return null;
    }
}
