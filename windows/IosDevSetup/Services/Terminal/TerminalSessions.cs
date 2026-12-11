namespace IosDevSetup.Services.Terminal;

/// <summary>One terminal tab: a shell session, or what is left of one (its exit code, or why it could not start).</summary>
public sealed class TerminalTab
{
    internal TerminalTab(string id, string name, TerminalKind kind) { Id = id; Name = name; Kind = kind; }

    public string Id { get; }
    public string Name { get; }
    public TerminalKind Kind { get; }
    public TerminalSession? Session { get; internal set; }
    /// <summary>Set when the shell ended with a code other than 0 (0 closes the tab).</summary>
    public int? ExitCode { get; internal set; }
    /// <summary>Set when the shell could not be started.</summary>
    public string? StartError { get; internal set; }
}

/// <summary>
/// The window's terminals. Used on the UI thread only; the sessions' exits come in on background threads and are
/// moved to the UI thread with <c>post</c>. No UI types, so the tests can link it.
/// </summary>
public sealed class TerminalSessions
{
    private readonly Action<Action> _post;
    private readonly Func<TerminalKind, TerminalSession?> _start;
    private readonly List<TerminalTab> _tabs = [];
    private readonly Dictionary<TerminalKind, int> _numbers = [];
    private int _ids;

    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="project">The project folder; null, empty or missing means the shell starts in the home folder.</param>
    /// <param name="distro">The WSL distro bash runs in.</param>
    public TerminalSessions(Action<Action> post, Func<string?> project, Func<string> distro)
        : this(post, kind => StartReal(kind, project(), distro())) { }

    internal TerminalSessions(Action<Action> post, Func<TerminalKind, TerminalSession?> start)
    {
        _post = post;
        _start = start;
    }

    private static TerminalSessions? _shared;

    /// <summary>The app's terminals; call <see cref="Init"/> once first.</summary>
    public static TerminalSessions Shared => _shared ?? throw new InvalidOperationException("TerminalSessions.Init was not called");

    public static void Init(Action<Action> post, Func<string?> project, Func<string> distro) =>
        _shared ??= new TerminalSessions(post, project, distro);

    public IReadOnlyList<TerminalTab> Tabs => _tabs.ToArray();

    public event Action<TerminalTab>? Added;
    public event Action<TerminalTab>? Removed;
    /// <summary>A tab got its exit code.</summary>
    public event Action<TerminalTab>? Changed;

    public static string NameFor(TerminalKind kind, int number) =>
        (kind == TerminalKind.PowerShell ? "PowerShell " : "bash ") + number;

    /// <summary>Starts a shell in a new tab (80x24; the page's first size message resizes it). A shell that cannot start
    /// still gets its tab, with <see cref="TerminalTab.StartError"/>.</summary>
    public TerminalTab Open(TerminalKind kind)
    {
        var number = _numbers.GetValueOrDefault(kind) + 1;
        _numbers[kind] = number;
        var tab = new TerminalTab("t" + ++_ids, NameFor(kind, number), kind);
        try { tab.Session = _start(kind); }
        catch (Exception e) { tab.StartError = e.Message; }
        _tabs.Add(tab);
        Added?.Invoke(tab);
        // Subscribe last: the exit is replayed to a late subscriber, and the tab must be known by then.
        if (tab.Session is { } session) session.Exited += code => _post(() => OnExited(tab, code));
        return tab;
    }

    internal void OnExited(TerminalTab tab, int code)
    {
        if (!_tabs.Contains(tab)) return; // closed by the user meanwhile
        if (code == 0)
        {
            Remove(tab);
            return;
        }
        tab.ExitCode = code;
        Changed?.Invoke(tab);
    }

    public void Close(string id)
    {
        if (_tabs.Find(t => t.Id == id) is { } tab) Remove(tab);
    }

    public void CloseAll()
    {
        foreach (var tab in _tabs.ToArray()) Remove(tab);
    }

    private void Remove(TerminalTab tab)
    {
        _tabs.Remove(tab);
        Removed?.Invoke(tab);
        // Ending the console can block for seconds: never on the UI thread.
        if (tab.Session is { } session) Task.Run(session.Dispose);
    }

    private static TerminalSession StartReal(TerminalKind kind, string? project, string distro)
    {
        var folder = !string.IsNullOrWhiteSpace(project) && Directory.Exists(project) ? project : null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var (file, args, dir) = TerminalLaunch.BuildEmbedded(kind, folder, distro, ShellPaths.Current(folder), home);
        return TerminalSession.Start(file, args, dir, 80, 24, ProcessJob.Shared);
    }
}
