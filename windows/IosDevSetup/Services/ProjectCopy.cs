namespace IosDevSetup.Services;

/// <summary>
/// init's copy of xtool's new project into the user's folder (empty or a fresh clone). Nothing there is ever
/// overwritten: what is there stays, and a .gitignore gets the lines it lacks. Every file and folder it creates is
/// recorded, and a .gitignore's bytes before its first merge, so <see cref="Undo"/> can put the folder back as it was
/// when a step fails half-way (init then works on it again). It never reads or writes through a link: a cloned
/// repository chooses its entries, and a link could lead outside the folder, or to a share where Windows signs in
/// with the user's credentials (<see cref="LocalPath"/>). Not thread-safe.
/// </summary>
/// <param name="beforeCopy">Called with each file's target just before it is copied (tests: a file appearing then).</param>
public sealed class ProjectCopy(Action<string>? beforeCopy = null)
{
    private readonly List<string> _files = [];     // created, in order
    private readonly List<string> _folders = [];   // created, in order (parents first)
    private readonly Dictionary<string, byte[]> _merged = new(StringComparer.OrdinalIgnoreCase);   // a merged file: its bytes before

    /// <summary>An entry init won't read or write through (<see cref="Refusal"/>).</summary>
    public sealed class RefusedException(string message) : IOException(message);

    /// <summary>Why init won't use the folder's entry <paramref name="name"/>: it is a link (symbolic link, junction),
    /// or its path leads off this computer. Null when it may.</summary>
    public static string? Refusal(string name, bool isLink, bool isSafe) =>
        isLink ? $"The folder's {name} is a link: init won't follow it."
        : !isSafe ? $"The folder's {name} isn't on this computer: init won't use it."
        : null;

    /// <summary>Why init can't work on <paramref name="folder"/> as it is (its .gitignore, which init merges); null
    /// when it can. Checked before xtool runs; the copy checks every entry again as it writes.</summary>
    public static string? FolderProblem(string folder) => Problem(Path.Combine(folder, ".gitignore"));

    private static string? Problem(string path) => Refusal(Path.GetFileName(path), IsLink(path), LocalPath.IsSafe(path));

    // The entry itself is a reparse point (a link, or anything else Windows would resolve): its own attributes,
    // not followed. One that can't be read counts as a link.
    private static bool IsLink(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    private static void Guard(string path)
    {
        if (Problem(path) is { } refusal) throw new RefusedException(refusal);
    }

    /// <summary>Copies <paramref name="from"/>'s entries into <paramref name="to"/>: those missing there (whole
    /// folders), a .gitignore merged. Throws on the first failure; what it made so far stays recorded for Undo.</summary>
    public void CopyInto(string from, string to, Action<string> log)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(from))
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(to, name);
            Guard(target);   // before Path.Exists, which follows a link (a dangling one looks free)
            if (name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                MergeGitignore(target, File.ReadAllText(entry));
                log("Added xtool's missing lines to your .gitignore.");
            }
            else if (Path.Exists(target)) log($"Kept your {name}.");
            else if (Directory.Exists(entry)) CopyFolder(entry, target);
            else CopyFile(entry, target);
        }
    }

    /// <summary>Adds <paramref name="template"/>'s missing lines to the .gitignore at <paramref name="path"/>, or
    /// writes it when there is none (<see cref="ProjectInit.MergeGitignore"/>).</summary>
    public void MergeGitignore(string path, string template)
    {
        Guard(path);
        if (!File.Exists(path))
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                _files.Add(path);
                using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                writer.Write(ProjectInit.MergeGitignore(null, template));
            }
            return;
        }
        var existing = File.ReadAllText(path);
        var merged = ProjectInit.MergeGitignore(existing, template);
        if (merged == existing) return;
        // Its text before the first change, unless init made it (Undo deletes it then).
        if (!_merged.ContainsKey(path) && !_files.Contains(path, StringComparer.OrdinalIgnoreCase))
            _merged[path] = File.ReadAllBytes(path);
        File.WriteAllText(path, merged);
    }

    /// <summary>Puts the folder back: deletes the files it created, then its folders when they are empty (one
    /// that holds something else stays), and writes back a merged .gitignore's original bytes. Never touches
    /// anything else. Problems are logged; true when all of it was undone.</summary>
    public bool Undo(Action<string> log)
    {
        var done = true;
        foreach (var file in Enumerable.Reverse(_files))
        {
            try
            {
                if (!File.Exists(file)) continue;
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"Couldn't remove {file}: {ex.Message}");
                done = false;
            }
        }
        foreach (var folder in Enumerable.Reverse(_folders))
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                if (Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    log($"Kept {folder}: it holds files init didn't make.");
                    done = false;
                    continue;
                }
                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"Couldn't remove {folder}: {ex.Message}");
                done = false;
            }
        }
        foreach (var (path, bytes) in _merged)
        {
            if (Problem(path) is { } refusal)
            {
                log($"Couldn't put back {path}: {refusal}");
                done = false;
                continue;
            }
            try { File.WriteAllBytes(path, bytes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"Couldn't put back {path}: {ex.Message}");
                done = false;
            }
        }
        _files.Clear();
        _folders.Clear();
        _merged.Clear();
        return done;
    }

    private void CopyFolder(string from, string to)
    {
        Guard(to);
        if (!Directory.Exists(to))
        {
            Directory.CreateDirectory(to);
            _folders.Add(to);
        }
        foreach (var file in Directory.EnumerateFiles(from)) CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.EnumerateDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    private void CopyFile(string from, string to)
    {
        beforeCopy?.Invoke(to);
        Guard(to);
        File.Copy(from, to, overwrite: false);   // throws when something is there: never replaced, never recorded
        _files.Add(to);
    }
}
