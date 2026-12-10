using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class EditorDocumentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "EditorDocumentTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public EditorDocumentTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "A.swift");
        File.WriteAllText(_path, "let a = 1\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private EditorDocument Open()
    {
        Assert.True(TextFile.TryRead(_path, out var content, out _));
        return new EditorDocument("1", _path, content!, new OpenDecision(OpenMode.Editable, null));
    }

    private void ChangeOnDisk(string text)
    {
        File.WriteAllText(_path, text);
        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddSeconds(5));
    }

    [Fact]
    public void Same_stamp_is_unchanged_other_stamp_is_changed_missing_is_deleted()
    {
        var doc = Open();
        Assert.Equal(DiskState.Unchanged, EditorDocument.Check(doc, TextFile.Stamp(_path)));

        ChangeOnDisk("let a = 22\n");
        Assert.Equal(DiskState.Changed, EditorDocument.Check(doc, TextFile.Stamp(_path)));
        Assert.False(doc.ConflictOnDisk);  // a clean tab just reloads

        File.Delete(_path);
        Assert.Equal(DiskState.Deleted, EditorDocument.Check(doc, TextFile.Stamp(_path)));
        Assert.True(doc.DeletedOnDisk);
    }

    // The watcher reports late (300 ms, longer while a build keeps writing) or not at all: a save looks at
    // the disk itself, so an outside change is never overwritten unseen.
    [Fact]
    public void A_save_looks_at_the_disk_first()
    {
        var doc = Open();
        doc.IsDirty = true;
        Assert.True(doc.MayWrite(TextFile.Stamp(_path)));

        ChangeOnDisk("let a = 22\n");  // not reported by the watcher yet
        Assert.False(doc.MayWrite(TextFile.Stamp(_path)));
        Assert.True(doc.ConflictOnDisk);

        doc.KeepMine();
        Assert.True(doc.MayWrite(TextFile.Stamp(_path)));
    }

    // Ctrl+S in the page saves even a tab the host thinks is clean: its text is the old file's.
    [Fact]
    public void A_clean_tab_saved_over_an_outside_change_is_a_conflict()
    {
        var doc = Open();
        ChangeOnDisk("let a = 22\n");
        Assert.False(doc.MayWrite(TextFile.Stamp(_path)));
        Assert.True(doc.ConflictOnDisk);
    }

    // Changed elsewhere, then deleted: nothing is left on disk to overwrite, so "Save puts it back" holds.
    [Fact]
    public void A_deleted_file_ends_the_conflict_and_saves_back()
    {
        var doc = Open();
        doc.IsDirty = true;
        ChangeOnDisk("let a = 22\n");
        EditorDocument.Check(doc, TextFile.Stamp(_path));
        Assert.True(doc.ConflictOnDisk);

        File.Delete(_path);
        Assert.Equal(DiskState.Deleted, EditorDocument.Check(doc, TextFile.Stamp(_path)));
        Assert.False(doc.ConflictOnDisk);
        Assert.True(doc.MayWrite(TextFile.Stamp(_path)));
    }

    [Fact]
    public void Our_own_save_is_not_a_change()
    {
        var doc = Open();
        TextFile.Save(_path, "let a = 3\n", doc.Format);
        (doc.StampTime, doc.StampLength) = TextFile.Stamp(_path)!.Value;
        Assert.Equal(DiskState.Unchanged, EditorDocument.Check(doc, TextFile.Stamp(_path)));
    }

    [Fact]
    public void Save_is_refused_after_a_conflict_until_keep_mine()
    {
        var doc = Open();
        doc.IsDirty = true;
        Assert.True(doc.CanSave);

        ChangeOnDisk("let a = 4\n");
        Assert.Equal(DiskState.Changed, EditorDocument.Check(doc, TextFile.Stamp(_path)));
        Assert.True(doc.ConflictOnDisk);
        Assert.False(doc.CanSave);

        doc.KeepMine();
        Assert.True(doc.CanSave);
        Assert.False(doc.ConflictOnDisk);
        // The disk version it was compared with is now the base: no new conflict for it.
        Assert.Equal(DiskState.Unchanged, EditorDocument.Check(doc, TextFile.Stamp(_path)));
    }

    [Fact]
    public void A_refused_reload_is_a_conflict_on_the_text_read()
    {
        var doc = Open();
        ChangeOnDisk("let a = 5\n");
        Assert.Equal(DiskState.Changed, EditorDocument.Check(doc, TextFile.Stamp(_path)));
        (doc.StampTime, doc.StampLength) = TextFile.Stamp(_path)!.Value;  // read for the reload
        doc.MarkConflict();
        Assert.False(doc.CanSave);
        doc.KeepMine();
        Assert.True(doc.CanSave);
        Assert.Equal(DiskState.Unchanged, EditorDocument.Check(doc, TextFile.Stamp(_path)));
    }

    [Fact]
    public void A_file_that_comes_back_is_no_longer_deleted()
    {
        var doc = Open();
        File.Delete(_path);
        EditorDocument.Check(doc, TextFile.Stamp(_path));
        File.WriteAllText(_path, "let a = 1\n");
        EditorDocument.Check(doc, TextFile.Stamp(_path));
        Assert.False(doc.DeletedOnDisk);
    }
}

public sealed class DiskWatcherTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DiskWatcherTests-" + Guid.NewGuid().ToString("N"));

    public DiskWatcherTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task Reports_changed_files_once_after_a_pause()
    {
        var calls = new List<IReadOnlyCollection<string>>();
        var path = Path.Combine(_dir, "A.swift");
        File.WriteAllText(path, "1");
        using var watcher = new DiskWatcher(_dir, paths => { lock (calls) calls.Add(paths); });
        File.WriteAllText(path, "12");
        File.AppendAllText(path, "3");
        await Task.Delay(1500);
        lock (calls)
        {
            Assert.Single(calls);
            Assert.Contains(calls[0], p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        }
    }

    // A build writes all the time, so the watcher is never quiet for 300 ms: changes still come within
    // about a second, not after the build.
    [Fact]
    public async Task Reports_within_a_second_while_events_keep_coming()
    {
        var calls = 0;
        using var watcher = new DiskWatcher(_dir, _ => Interlocked.Increment(ref calls));
        var path = Path.Combine(_dir, "A.swift");
        for (var i = 0; i < 20; i++)
        {
            watcher.Add(path);
            await Task.Delay(100);
        }
        Assert.True(Volatile.Read(ref calls) >= 1);
    }

    // Closing the last tab or the project during a build: an event already on its way reaches the disposed
    // timer. An exception there, on a pool thread, would end the app; Timer.Change returns false instead.
    [Fact]
    public void Events_after_dispose_are_ignored()
    {
        var watcher = new DiskWatcher(_dir, _ => { });
        watcher.Dispose();
        watcher.Add(Path.Combine(_dir, "A.swift"));
        watcher.Lost();
    }
}
