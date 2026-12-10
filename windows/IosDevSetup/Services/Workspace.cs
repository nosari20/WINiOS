namespace IosDevSetup.Services;

/// <summary>The open project (an xtool folder: Package.swift and xtool.yml) and the recent list.
/// Call from the UI thread; <see cref="Changed"/> is raised on it.</summary>
public sealed class Workspace
{
    public const int MaxRecent = 10;

    public static Workspace Current { get; } = new();

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    public event EventHandler? Changed;

    /// <summary>The project folder, or "" when none is open.</summary>
    public string Path => Settings.ProjectPath;

    public bool IsOpen => Settings.ProjectPath.Length > 0 && Directory.Exists(Settings.ProjectPath);

    /// <summary>The folder has a Package.swift (checked on disk, not from the last status).</summary>
    public bool IsProject => IsOpen && File.Exists(System.IO.Path.Combine(Path, "Package.swift"));

    private string? _namePath, _name;

    /// <summary>The package name from Package.swift, else the folder name. Read from disk, so it is
    /// right as soon as a project opens, before the next status check.</summary>
    public string Name
    {
        get
        {
            if (!IsOpen) return "No project";
            if (_namePath != Path)
            {
                _namePath = Path;
                _name = ProjectFiles.ReadProductName(Path) ?? new DirectoryInfo(Path).Name;
            }
            return _name!;
        }
    }

    public IReadOnlyList<string> Recent => Settings.RecentProjects;

    public async Task OpenAsync(string folder)
    {
        folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
        Settings.ProjectPath = folder;
        Settings.RecentProjects.RemoveAll(p => string.Equals(p, folder, StringComparison.OrdinalIgnoreCase));
        Settings.RecentProjects.Insert(0, folder);
        if (Settings.RecentProjects.Count > MaxRecent)
            Settings.RecentProjects.RemoveRange(MaxRecent, Settings.RecentProjects.Count - MaxRecent);
        Settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
        await State.RefreshNowAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task CloseAsync()
    {
        Settings.ProjectPath = "";
        Settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
        await State.RefreshNowAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ForgetRecent(string folder)
    {
        Settings.RecentProjects.RemoveAll(p => string.Equals(p, folder, StringComparison.OrdinalIgnoreCase));
        Settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearRecent()
    {
        Settings.RecentProjects.Clear();
        Settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps the recent list in step with a project opened before the list existed.</summary>
    public void Init()
    {
        if (IsOpen && !Settings.RecentProjects.Any(p => string.Equals(p, Path, StringComparison.OrdinalIgnoreCase)))
        {
            Settings.RecentProjects.Insert(0, Path);
            Settings.Save();
        }
    }
}
