namespace IosDevSetup.Services;

/// <summary>A file open in the built-in editor: what the app knows of it (its text lives in the page).</summary>
public sealed class EditorDocument
{
    public EditorDocument(string id, string path, TextFileContent content, OpenDecision decision)
    {
        Id = id;
        Path = System.IO.Path.GetFullPath(path);
        Key = EditorPolicy.Key(path);
        Format = content.Format;
        StampTime = content.LastWriteUtc;
        StampLength = content.Length;
        IsReadOnly = decision.Mode != OpenMode.Editable;
        ReadOnlyReason = IsReadOnly ? decision.Reason : null;
    }

    /// <summary>The page's id for this file's model.</summary>
    public string Id { get; }
    public string Path { get; }
    /// <summary>One key per file however its path is spelled (<see cref="EditorPolicy.Key"/>).</summary>
    public string Key { get; }
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>How the file is written; a save keeps it.</summary>
    public TextFileFormat Format { get; set; }
    public bool IsReadOnly { get; }
    public string? ReadOnlyReason { get; }

    /// <summary>The page has this file's text. A restored tab gets it when first shown.</summary>
    public bool InPage { get; set; }

    /// <summary>The page has text that isn't saved.</summary>
    public bool IsDirty { get; set; }

    /// <summary>The file's last write time and length when last read or saved here: a different stamp
    /// on disk means another program changed it.</summary>
    public DateTime StampTime { get; set; }
    public long StampLength { get; set; }

    /// <summary>The caret, 1-based, as the page last reported it.</summary>
    public int Line { get; set; } = 1;
    public int Column { get; set; } = 1;

    /// <summary>The file changed on disk while this tab had unsaved changes.</summary>
    public bool ConflictOnDisk { get; set; }
    /// <summary>The file was deleted or moved away.</summary>
    public bool DeletedOnDisk { get; set; }

    /// <summary>A save would overwrite changes made elsewhere that the user hasn't seen: not until they choose.</summary>
    public bool CanSave => !IsReadOnly && !ConflictOnDisk;

    private (DateTime, long)? _conflictStamp;

    /// <summary>A reload was sent to the page; its Changed answer says whether it took it.</summary>
    public bool PendingReload { get; set; }

    /// <summary>The page kept its edits over the disk text last read (stamp already updated): a conflict on that text.</summary>
    public void MarkConflict()
    {
        ConflictOnDisk = true;
        _conflictStamp = (StampTime, StampLength);
    }

    /// <summary>The user keeps their version over the one on disk: the next save overwrites it.</summary>
    public void KeepMine()
    {
        if (_conflictStamp is { } stamp) (StampTime, StampLength) = stamp;
        _conflictStamp = null;
        ConflictOnDisk = false;
    }

    /// <summary>
    /// Just before a save, with the file's stamp now (null when missing). The watcher reports late (300 ms,
    /// up to a second while a build writes) or not at all, so a save looks at the disk itself: a file changed
    /// since this tab read it is a conflict, even in a tab the host thinks clean (its text is the old file's).
    /// </summary>
    public bool MayWrite((DateTime LastWriteUtc, long Length)? stamp)
    {
        if (stamp is not { } disk)
        {
            DeletedOnDisk = true;
            EndConflict();
        }
        else if (disk.LastWriteUtc != StampTime || disk.Length != StampLength)
        {
            DeletedOnDisk = false;
            ConflictOnDisk = true;
            _conflictStamp = disk;
        }
        return CanSave;
    }

    /// <summary>Nothing is left on disk to overwrite: Save puts the file back.</summary>
    private void EndConflict()
    {
        ConflictOnDisk = false;
        _conflictStamp = null;
    }

    /// <summary>
    /// Compares the file on disk (its stamp, null when missing) with what this tab last read or wrote.
    /// A change under unsaved edits is a conflict; a clean tab can just reload.
    /// </summary>
    public static DiskState Check(EditorDocument doc, (DateTime LastWriteUtc, long Length)? stamp)
    {
        if (stamp is not { } disk)
        {
            doc.DeletedOnDisk = true;
            doc.EndConflict();
            return DiskState.Deleted;
        }
        doc.DeletedOnDisk = false;
        if (disk.LastWriteUtc == doc.StampTime && disk.Length == doc.StampLength) return DiskState.Unchanged;
        if (doc.IsDirty)
        {
            doc.ConflictOnDisk = true;
            doc._conflictStamp = disk;
        }
        return DiskState.Changed;
    }
}

public enum DiskState { Unchanged, Changed, Deleted }
