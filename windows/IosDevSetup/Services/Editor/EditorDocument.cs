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
}
