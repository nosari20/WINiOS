using System.Runtime.InteropServices;

namespace IosDevSetup.Services;

/// <summary>
/// The explorer's file operations: new file, new folder, rename, delete. Nothing is ever replaced: an item
/// that exists already is an error. Deleting moves to the Recycle Bin where Windows has one.
/// </summary>
public static class FileOps
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Why the name can't be used for a file or folder, or null when it can.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Type a name.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return "A name can't contain \\ / : * ? \" < > |.";
        if (name is "." or "..") return $"\"{name}\" isn't a name for a file or folder.";
        if (name[^1] is '.' or ' ') return "A name can't end with a dot or a space.";
        var stem = name.Split('.')[0].TrimEnd();
        if (Reserved.Contains(stem)) return $"{stem} is reserved by Windows.";
        return null;
    }

    /// <summary>What a new file starts with: a Swift file imports Foundation, others are empty.</summary>
    public static string NewFileText(string name) =>
        Path.GetExtension(name).Equals(".swift", StringComparison.OrdinalIgnoreCase) ? "import Foundation\n\n" : "";

    /// <summary>Creates the file in <paramref name="folder"/>; its path.</summary>
    /// <exception cref="IOException">Something with that name exists.</exception>
    public static string CreateFile(string folder, string name)
    {
        var path = Target(folder, name);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            writer.Write(NewFileText(name));
        return path;
    }

    /// <summary>Creates the folder in <paramref name="folder"/>; its path.</summary>
    /// <exception cref="IOException">Something with that name exists.</exception>
    public static string CreateFolder(string folder, string name)
    {
        var path = Target(folder, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Renames a file or folder in place (a change of case only, too); its new path.</summary>
    /// <exception cref="IOException">Another item has that name.</exception>
    public static string Rename(string path, string newName)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        var folder = Path.GetDirectoryName(path)!;
        var oldName = Path.GetFileName(path);
        if (string.Equals(oldName, newName, StringComparison.Ordinal)) return path;
        if (NameProblem(newName) is { } problem) throw new IOException(problem);
        var target = Path.Combine(folder, newName);
        // A change of case only: Windows sees the item itself under the new name, so look for another item
        // with exactly that name (a folder where case matters, inside Ubuntu, can hold both).
        var taken = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)
            ? Directory.EnumerateFileSystemEntries(folder).Any(e => string.Equals(Path.GetFileName(e), newName, StringComparison.Ordinal))
            : File.Exists(target) || Directory.Exists(target);
        if (taken) throw new IOException($"{newName} already exists.");
        // File.Move and Directory.Move rename a change of case in place.
        Move(path, target, Directory.Exists(path));
        return target;
    }

    /// <summary>True when <paramref name="file"/> is <paramref name="item"/> or inside that folder.</summary>
    public static bool IsSameOrInside(string file, string item)
    {
        file = Path.TrimEndingDirectorySeparator(Path.GetFullPath(file));
        item = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item));
        return file.Equals(item, StringComparison.OrdinalIgnoreCase)
            || file.StartsWith(item + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Moves a file or folder to the Recycle Bin, without a dialog. False when Windows couldn't (the item
    /// is in use, or it is on a drive without a Recycle Bin: call <see cref="DeleteForGood"/> after asking).
    /// </summary>
    public static bool Recycle(string path)
    {
        var op = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = Path.GetFullPath(path) + "\0\0",
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofWantNukeWarning,
        };
        return SHFileOperationW(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(path) && !Directory.Exists(path);
    }

    /// <summary>Deletes for good (no Recycle Bin): for the WSL share, after the user said so.</summary>
    public static void DeleteForGood(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }

    private static string Target(string folder, string name)
    {
        if (NameProblem(name) is { } problem) throw new IOException(problem);
        var path = Path.Combine(folder, name);
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException($"{name} already exists.");
        return path;
    }

    private static void Move(string from, string to, bool isFolder)
    {
        if (isFolder) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x4, FofNoConfirmation = 0x10, FofAllowUndo = 0x40, FofNoErrorUi = 0x400,
        FofWantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOpStruct op);
}
