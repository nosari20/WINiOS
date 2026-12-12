using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IosDevSetup.Services;

/// <summary>
/// init's copy of xtool's new project into the user's folder (empty or a fresh clone). Nothing there is ever
/// overwritten: what is there stays, and a .gitignore gets the lines it lacks. Every file and folder it creates is
/// recorded, and a .gitignore's bytes before its first merge, so <see cref="Undo"/> can put the folder back as it was
/// when a step fails half-way (init then works on it again).
/// <para>It never reads or writes through a link: a cloned repository chooses its entries, and a link could lead
/// outside the folder, or to a share where Windows signs in with the user's credentials (<see cref="LocalPath"/>).
/// Files and folders are created with "create new" on the entry itself (a link there, even a dangling one, makes it
/// fail rather than be followed), a merged .gitignore is opened once, as the entry itself, and checked through that
/// handle, and a folder init made is checked again around each file written into it, so one swapped for a link
/// meanwhile stops the copy (and the rollback runs).</para>
/// Not thread-safe.
/// </summary>
/// <param name="beforeCopy">Called with each file's target just before it is created (tests: something appearing then).</param>
/// <param name="afterCopy">Called with each file's target once it is written (tests: a folder swapped then).</param>
public sealed partial class ProjectCopy(Action<string>? beforeCopy = null, Action<string>? afterCopy = null)
{
    private readonly List<string> _files = [];     // created, in order
    private readonly List<string> _folders = [];   // created, in order (parents first)
    private readonly Dictionary<string, byte[]> _merged = new(StringComparer.OrdinalIgnoreCase);   // a merged file: its bytes before

    /// <summary>An entry init won't read or write through.</summary>
    public sealed class RefusedException(string message) : IOException(message);

    public const string LinkedGitignore = "The folder's .gitignore is a link: init won't follow it.";
    public const string OffThisComputer =
        "init works on folders on this computer: this one is on a network drive or share (or a link leads there).";

    /// <summary>Why init won't work on a folder: it isn't on this computer (<see cref="LocalPath.IsSafe"/>), or its
    /// .gitignore, which init merges, is a link. Null when it will.</summary>
    public static string? Refusal(bool folderIsSafe, bool gitignoreIsLink) =>
        !folderIsSafe ? OffThisComputer : gitignoreIsLink ? LinkedGitignore : null;

    /// <summary><see cref="Refusal"/> for <paramref name="folder"/>, checked before xtool runs; the copy checks
    /// every entry again as it writes.</summary>
    public static string? FolderProblem(string folder) =>
        Refusal(LocalPath.IsSafe(folder), IsLink(Path.Combine(folder, ".gitignore")));

    // The entry itself is a reparse point (a link, or anything else Windows would resolve): its own attributes,
    // not followed. One that can't be read counts as a link.
    private static bool IsLink(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    /// <summary>Copies <paramref name="from"/>'s entries into <paramref name="to"/>: those missing there (whole
    /// folders), a .gitignore merged; what is there, a link included, is kept and never followed. Throws on the
    /// first failure; what it made so far stays recorded for Undo.</summary>
    public void CopyInto(string from, string to, Action<string> log)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(from))
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(to, name);
            var link = IsLink(target);   // Path.Exists follows a link: a dangling one looks free
            if (name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) && (link || File.Exists(target)))
            {
                MergeGitignore(target, File.ReadAllText(entry));
                log("Added xtool's missing lines to your .gitignore.");
            }
            else if (link || Path.Exists(target)) log($"Kept your {name}.");
            else if (Directory.Exists(entry)) CopyFolder(entry, target);
            else CopyFile(entry, target);
        }
    }

    /// <summary>Adds <paramref name="template"/>'s missing lines to the .gitignore at <paramref name="path"/>, or
    /// writes it when there is none (<see cref="ProjectInit.MergeGitignore"/>). Refuses a link.</summary>
    public void MergeGitignore(string path, string template)
    {
        if (IsLink(path)) throw new RefusedException(LinkedGitignore);
        if (!File.Exists(path))
        {
            using var created = new FileStream(CreateNew(path), FileAccess.Write);
            _files.Add(path);
            created.Write(new UTF8Encoding(false).GetBytes(ProjectInit.MergeGitignore(null, template)));
            return;
        }
        // Read through a read-only handle first: a read-only .gitignore that has every line is fine as it is.
        using (var reading = OpenEntry(path, write: false))
        {
            var current = ReadText(reading).Text;
            if (ProjectInit.MergeGitignore(current, template) == current) return;
        }
        using var stream = OpenEntry(path, write: true);   // as the entry itself again, link-checked again
        var (bytes, existing) = ReadText(stream);
        var merged = ProjectInit.MergeGitignore(existing, template);
        if (merged == existing) return;
        // Its bytes before the first change, unless init made it (Undo deletes it then).
        if (!_merged.ContainsKey(path) && !_files.Contains(path, StringComparer.OrdinalIgnoreCase)) _merged[path] = bytes;
        Rewrite(stream, new UTF8Encoding(false).GetBytes(merged));
    }

    /// <summary>Puts the folder back: deletes the files it created, then its folders when they are empty (one
    /// that holds something else, or became a link or sits under one, stays), and writes back a merged .gitignore's original bytes.
    /// Never touches anything else, nor anything through a link. Problems are logged; true when all of it was undone.</summary>
    public bool Undo(Action<string> log)
    {
        var done = true;
        void Problem(string what) { log(what); done = false; }

        foreach (var file in Enumerable.Reverse(_files))
        {
            try
            {
                if (IsLink(file) || LinkedAncestor(file) != null) { Problem($"Kept {file}: it is a link now, or under one."); continue; }
                if (!File.Exists(file)) continue;
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Problem($"Couldn't remove {file}: {ex.Message}"); }
        }
        foreach (var folder in Enumerable.Reverse(_folders))
        {
            try
            {
                if (IsLink(folder) || LinkedAncestor(folder) != null) { Problem($"Kept {folder}: it is a link now, or under one."); continue; }
                if (!Directory.Exists(folder)) continue;
                if (Directory.EnumerateFileSystemEntries(folder).Any()) { Problem($"Kept {folder}: it holds files init didn't make."); continue; }
                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Problem($"Couldn't remove {folder}: {ex.Message}"); }
        }
        foreach (var (path, bytes) in _merged)
        {
            try
            {
                using var stream = OpenEntry(path, write: true);
                Rewrite(stream, bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Problem($"Couldn't put back {path}: {ex.Message}"); }
        }
        _files.Clear();
        _folders.Clear();
        _merged.Clear();
        return done;
    }

    private void CopyFolder(string from, string to)
    {
        // Fails when anything is there (the caller saw nothing): a folder or a link that appeared meanwhile isn't
        // written into; nor is one under a folder init made that became a link meanwhile.
        CheckAncestors(to);
        if (!CreateDirectoryW(to, IntPtr.Zero)) throw Win32Error(to);
        _folders.Add(to);
        foreach (var file in Directory.EnumerateFiles(from)) CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.EnumerateDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    private void CopyFile(string from, string to)
    {
        beforeCopy?.Invoke(to);
        CheckAncestors(to);
        using (var output = new FileStream(CreateNew(to), FileAccess.Write))   // never replaced: fails when anything is there
        {
            _files.Add(to);
            using var input = File.OpenRead(from);
            input.CopyTo(output);
        }
        afterCopy?.Invoke(to);
        CheckAncestors(to);   // swapped while it was written: stop (Undo removes the file, made new by init)
    }

    // Every folder init made that holds the path must still be a folder, not a link put in its place.
    private void CheckAncestors(string path)
    {
        if (LinkedAncestor(path) is { } folder)
            throw new RefusedException($"{folder} became a link while init copied into it: init won't follow it.");
    }

    // The folder init made, holding the path, that is a link now; null when none is.
    private string? LinkedAncestor(string path) =>
        _folders.FirstOrDefault(folder => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && IsLink(folder));

    // ------------------------------------------------------------------ the entry itself, never a link's target
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareRead = 1;
    private const uint CreateNewDisposition = 1, OpenExisting = 3, OpenReparsePoint = 0x00200000, AttributeNormal = 0x80;

    // A new file at path: fails when anything is there, a link (even a dangling one) included.
    private static SafeFileHandle CreateNew(string path) =>
        Handle(path, CreateFileW(path, GenericWrite, 0, IntPtr.Zero, CreateNewDisposition, AttributeNormal | OpenReparsePoint, IntPtr.Zero));

    // The existing file at path, opened as the entry itself (for reading, or reading and writing); a link (or any
    // reparse point) is refused through the handle.
    private static FileStream OpenEntry(string path, bool write)
    {
        var handle = Handle(path, CreateFileW(path, write ? GenericRead | GenericWrite : GenericRead, ShareRead, IntPtr.Zero,
            OpenExisting, OpenReparsePoint, IntPtr.Zero));
        if (File.GetAttributes(handle).HasFlag(FileAttributes.ReparsePoint))
        {
            handle.Dispose();
            throw new RefusedException(Path.GetFileName(path).Equals(".gitignore", StringComparison.OrdinalIgnoreCase)
                ? LinkedGitignore : $"{path} is a link: init won't follow it.");
        }
        return new FileStream(handle, write ? FileAccess.ReadWrite : FileAccess.Read);
    }

    private static (byte[] Bytes, string Text) ReadText(FileStream stream)
    {
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (bytes, reader.ReadToEnd());
    }

    private static void Rewrite(FileStream stream, byte[] bytes)
    {
        stream.SetLength(0);
        stream.Position = 0;
        stream.Write(bytes);
    }

    private static SafeFileHandle Handle(string path, SafeFileHandle handle)
    {
        if (!handle.IsInvalid) return handle;
        var error = Win32Error(path);
        handle.Dispose();
        throw error;
    }

    private static IOException Win32Error(string path)
    {
        var code = Marshal.GetLastPInvokeError();
        return new IOException($"{path}: {new Win32Exception(code).Message}", unchecked((int)0x80070000) | code);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);
}
