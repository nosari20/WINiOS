namespace IosDevSetup.Services;

/// <summary>
/// The configuration files of a project, read together for the Project page and written back only
/// where something changed: xtool.yml, the Info.plist and entitlements it names, Package.swift (minimum
/// iOS) and Package.resolved (read only). Comments and unknown keys are kept.
/// </summary>
public sealed class ProjectConfig
{
    public const string DefaultInfoFile = "Info.plist";
    public const string DefaultEntitlementsFile = "App.entitlements";

    private string? _xtoolText;
    private string? _infoText;
    private string? _entitlementsText;
    private string? _manifestText;

    public string Folder { get; }
    public XtoolConfig Xtool { get; private set; } = XtoolConfig.Create();
    public Plist? Info { get; private set; }
    public Plist? Entitlements { get; private set; }
    /// <summary>The entitlements file as read (for line numbers), or null.</summary>
    public string? EntitlementsText => _entitlementsText;
    public PackageManifest? Manifest { get; private set; }
    public PackageResolved? Resolved { get; private set; }
    /// <summary>A file that couldn't be read ("Info.plist: not a valid plist"), for the page.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>The minimum iOS version to write to Package.swift, or null to leave it.</summary>
    public string? NewIosTarget { get; set; }

    private ProjectConfig(string folder) => Folder = folder;

    private string XtoolFile => Path.Combine(Folder, "xtool.yml");
    private string ManifestFile => Path.Combine(Folder, "Package.swift");
    public string? InfoFile => Xtool.InfoPath is { Length: > 0 } p ? Inside(p) : null;
    public string? EntitlementsFile => Xtool.EntitlementsPath is { Length: > 0 } p ? Inside(p) : null;

    // A path from xtool.yml, relative to the project; null when it leaves the project folder.
    private string? Inside(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Folder)) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public static ProjectConfig Load(string folder)
    {
        var config = new ProjectConfig(folder);
        config.Reload();
        return config;
    }

    public void Reload()
    {
        Problems.Clear();
        NewIosTarget = null;
        _xtoolText = Read(XtoolFile);
        Xtool = _xtoolText is { Length: > 0 } yml ? XtoolConfig.Parse(yml) : XtoolConfig.Create();
        Info = Entitlements = null;
        _infoText = _entitlementsText = null;
        if (InfoFile is { } info && Read(info) is { } infoText)
        {
            _infoText = infoText;
            Info = ParsePlist(infoText, Xtool.InfoPath!);
        }
        if (EntitlementsFile is { } ent && Read(ent) is { } entText)
        {
            _entitlementsText = entText;
            Entitlements = ParsePlist(entText, Xtool.EntitlementsPath!);
        }
        _manifestText = Read(ManifestFile);
        Manifest = _manifestText is { Length: > 0 } swift ? PackageManifest.Parse(swift) : null;
        var resolved = Read(Path.Combine(Folder, "Package.resolved"));
        Resolved = resolved != null && PackageResolved.TryParse(resolved, out var r) ? r : null;
    }

    private Plist? ParsePlist(string text, string name)
    {
        try { return Plist.Parse(text); }
        catch (FormatException ex) { Problems.Add($"{name}: {ex.Message}"); return null; }
    }

    private static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>The Info.plist to edit: the one xtool.yml names, or a new one it will name on save.</summary>
    public Plist EnsureInfo()
    {
        if (Info != null) return Info;
        if (string.IsNullOrEmpty(Xtool.InfoPath) || InfoFile == null) Xtool.InfoPath = DefaultInfoFile;
        return Info = Plist.Create();
    }

    public Plist EnsureEntitlements()
    {
        if (Entitlements != null) return Entitlements;
        if (string.IsNullOrEmpty(Xtool.EntitlementsPath) || EntitlementsFile == null) Xtool.EntitlementsPath = DefaultEntitlementsFile;
        return Entitlements = Plist.Create();
    }

    /// <summary>Writes the files that changed; returns their names ("xtool.yml, Info.plist"). Throws
    /// <see cref="ProjectFileChangedException"/>, having written nothing, when one of them changed on disk
    /// since it was read.</summary>
    public List<string> Save()
    {
        var writes = new List<(string File, string Name, string? Read, string Text)>();
        void Plan(string file, string name, string? read, string text)
        {
            if (read != text) writes.Add((file, name, read, text));
        }

        if (NewIosTarget is { Length: > 0 } target && target != Manifest?.IosDeploymentTarget)
        {
            var edit = PackageManifest.SetIosDeploymentTarget(_manifestText ?? "", target);
            if (!edit.Succeeded) throw new InvalidOperationException("Package.swift: " + edit.Error);
            Plan(ManifestFile, "Package.swift", _manifestText, edit.Text);
        }
        if (Info != null && InfoFile is { } info) Plan(info, Xtool.InfoPath!, _infoText, Info.ToXml());
        if (Entitlements != null && EntitlementsFile is { } ent) Plan(ent, Xtool.EntitlementsPath!, _entitlementsText, Entitlements.ToXml());
        // xtool.yml last: it may name the files just written.
        Plan(XtoolFile, "xtool.yml", _xtoolText, Xtool.ToText());

        var changed = writes.Where(w => Read(w.File) != w.Read).Select(w => w.Name).ToList();
        if (changed.Count > 0) throw new ProjectFileChangedException(changed);
        foreach (var w in writes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(w.File)!);
            File.WriteAllText(w.File, w.Text);
        }
        Reload();
        return writes.Select(w => w.Name).ToList();
    }
}

/// <summary>A project file changed on disk after the Project page read it: saving would overwrite that change.</summary>
public sealed class ProjectFileChangedException(IReadOnlyList<string> files) : IOException(
    $"{string.Join(", ", files)} changed on disk after this page read {(files.Count == 1 ? "it" : "them")} " +
    "(in the Code view or another program). Nothing was saved.")
{
    /// <summary>The files, as the project names them ("xtool.yml", "Config/Info.plist").</summary>
    public IReadOnlyList<string> Files { get; } = files;
}
