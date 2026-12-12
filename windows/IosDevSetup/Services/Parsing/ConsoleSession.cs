namespace IosDevSetup.Services;

/// <summary>What a line from launch-app.sh console is.</summary>
public enum SessionOutput
{
    /// <summary>"@@pid N name": the app is open.</summary>
    Opened,
    /// <summary>"@@exited N": the app ended.</summary>
    Exited,
    /// <summary>Anything else: the app's (or the launcher's) output, to show.</summary>
    Line,
}

/// <summary>
/// One console launch (the window's Console tab shows one at a time): its launcher's markers, how it ended, and its
/// own command-line follower, if any. A session never reaches another session's follower, even when it ends after
/// the next one started. <see cref="Read"/> on the launcher's reader thread; the rest on the UI thread.
/// </summary>
public sealed partial class ConsoleSession(ConsoleFollower? follower) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _opened, _exited;

    /// <summary>Cancelled to stop the launcher (Detach, take-over): the app keeps running.</summary>
    public CancellationToken Token => _cts.Token;

    public bool Opened => _opened;
    public int? Pid { get; private set; }
    /// <summary>When "@@pid" came (UTC); null before.</summary>
    public DateTime? OpenedAt { get; private set; }
    /// <summary>The last line that wasn't blank (why it couldn't be opened, when it wasn't).</summary>
    public string? Last { get; set; }
    public bool Detaching { get; private set; }
    public bool TakenOver { get; private set; }

    /// <summary>The app ended by itself (or was closed), not because the console was detached.</summary>
    public bool Quit => _exited && !Detaching;

    /// <summary>Reads a launcher line; an app line goes to the follower too.</summary>
    public SessionOutput Read(string line)
    {
        if (line.StartsWith("@@pid ", StringComparison.Ordinal))
        {
            if (line.Split(' ', 3) is [_, var id, ..] && int.TryParse(id, out var pid)) Pid = pid;
            OpenedAt = DateTime.UtcNow;
            _opened = true;
            return SessionOutput.Opened;
        }
        if (line.StartsWith("@@exited", StringComparison.Ordinal))
        {
            _exited = true;
            return SessionOutput.Exited;
        }
        if (!string.IsNullOrWhiteSpace(line)) Last = line.Trim();
        follower?.OnLine(line);
        return SessionOutput.Line;
    }

    /// <summary>Stops showing the output (Detach); the app keeps running.</summary>
    public void Detach()
    {
        Detaching = true;
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }   // already over
    }

    /// <summary>A command-line --console launch takes the console.</summary>
    public void TakeOver()
    {
        TakenOver = true;
        Detach();
    }

    /// <summary>How the session ended, for its follower.</summary>
    public FollowEnd End(string? crash) =>
        Quit ? (crash == null ? FollowEnd.AppQuit : FollowEnd.AppCrashed) : TakenOver ? FollowEnd.TakenOver : FollowEnd.Detached;

    /// <summary>Tells the follower how it ended (<paramref name="crash"/>: <see cref="FollowLimit.CrashDetail"/>, for a
    /// quit). Nothing when the app never opened: the launch's result says why.</summary>
    public void Finish(string? crash)
    {
        if (_opened) follower?.End(End(crash), crash);
    }

    /// <summary>The app quit while its console was attached: look for a crash report, unless this window closed
    /// the app since it opened (close-app, stop, or run closing it to install again; <paramref name="closedAt"/>:
    /// when the window last started closing it, UTC). Whatever command runs meanwhile, a build say, the lookup is
    /// made: a crash then is still a crash.</summary>
    public static bool LooksForCrash(DateTime? openedAt, DateTime? closedAt) =>
        openedAt == null || closedAt == null || closedAt < openedAt;

    public void Dispose() => _cts.Dispose();
}
