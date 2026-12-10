using System.Text.Json;
using System.Text.Json.Serialization;

namespace IosDevSetup.Services;

/// <summary>User settings, stored as JSON in %LOCALAPPDATA%\iOSDevSetup\settings.json.</summary>
public sealed class AppSettings
{
    public string Distro { get; set; } = "Ubuntu";
    public string ProjectPath { get; set; } = DefaultProjectPath();
    public string? XipPath { get; set; }
    public string Configuration { get; set; } = "debug";
    // The old log page saved the project name here as a filter (LogFilter); with the log now following
    // the app itself, that would hide every line, so the text filter has a new name.
    public string LogMatch { get; set; } = "";
    /// <summary>Device log shows every process, not only the project's app.</summary>
    public bool LogAllProcesses { get; set; }
    /// <summary>Last Apple ID used to sign in (the password is never stored).</summary>
    public string AppleId { get; set; } = "";
    /// <summary>The ScreenCast xtool project (ios/ScreenCast), once found or chosen.</summary>
    public string ScreenCastPath { get; set; } = "";

    /// <summary>Projects opened before, newest first.</summary>
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>Program that opens source files; empty means Visual Studio Code (found automatically).</summary>
    public string EditorPath { get; set; } = "";
    /// <summary>Its arguments, with {file}, {line} and {col}; empty means VS Code's --goto.</summary>
    public string EditorArgs { get; set; } = "";
    /// <summary>Where files open: "builtin" (the Code view) or "external" (the editor above).</summary>
    public string OpenFilesIn { get; set; } = "builtin";
    /// <summary>Text size in the built-in editor (8 to 32); Ctrl+= and Ctrl+- change it there too.</summary>
    public int EditorFontSize { get; set; } = 14;
    /// <summary>Show the device log, filtered to the app, once Run has opened it.</summary>
    public bool LogOnRun { get; set; } = true;

    /// <summary>How VS Code opens projects: "wsl" (Remote - WSL: Swift language server with the iOS SDK),
    /// "windows" (plain Windows VS Code) or "auto" (WSL when the WSL extension is installed).</summary>
    public string VsCodeMode { get; set; } = "auto";
    /// <summary>Run opens the app with its console (print output) in the Console tab, instead of plainly.</summary>
    public bool ConsoleOnRun { get; set; }
    /// <summary>Windows notification and taskbar flash when a command ends while the window is in the background.</summary>
    public bool Notifications { get; set; } = true;
    /// <summary>Build when a Swift file of the project is saved (when the editor gives no live errors).</summary>
    public bool BuildOnSave { get; set; }
    /// <summary>"system", "light" or "dark".</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Smaller controls and spacing.</summary>
    public bool Compact { get; set; }
    /// <summary>An app was opened on the device from here once (the Environment checklist's last step).</summary>
    public bool HasRunApp { get; set; }
    /// <summary>Whether each signing team (by team ID) is a free one, learned from the lifetime of its
    /// profiles on the device (7 days free, a year paid). Run and Export .ipa warn about paid capabilities with it.</summary>
    public Dictionary<string, bool> TeamIsFree { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Commands run from the palette, newest first (shown first there).</summary>
    public List<string> RecentCommands { get; set; } = [];
    /// <summary>Settings of each project, by folder.</summary>
    public Dictionary<string, ProjectPrefs> Projects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The settings of a project folder (created on first use).</summary>
    public ProjectPrefs For(string folder)
    {
        if (!Projects.TryGetValue(folder, out var prefs)) Projects[folder] = prefs = new ProjectPrefs();
        return prefs;
    }

    // Window layout
    /// <summary>Normal window bounds in screen pixels (x, y, width, height); null until first closed.</summary>
    public int[]? WindowBounds { get; set; }
    public bool WindowMaximized { get; set; }
    public bool ExplorerVisible { get; set; } = true;
    public double ExplorerWidth { get; set; } = 260;
    public bool DockVisible { get; set; } = true;
    public double DockHeight { get; set; } = 250;

    /// <summary>Settings, logs and crash reports. IOSDEVSETUP_DATA replaces it, to try a build next
    /// to the copy in use without sharing its settings.</summary>
    [JsonIgnore]
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("IOSDEVSETUP_DATA") is { Length: > 0 } dir ? Path.GetFullPath(dir)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iOSDevSetup");

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJsonContext.Default.AppSettings));
        }
        catch { }
    }

    private static string DefaultProjectPath() => "";
}

/// <summary>What is remembered for each project.</summary>
public sealed class ProjectPrefs
{
    /// <summary>Device log text filter.</summary>
    public string LogMatch { get; set; } = "";
    /// <summary>Hidden device log levels, e.g. ["Debug"].</summary>
    public List<string>? LogHiddenLevels { get; set; }
    /// <summary>Arguments passed to the app when Run opens it with its console.</summary>
    public string LaunchArguments { get; set; } = "";
    /// <summary>Environment variables for the app, one KEY=value per line.</summary>
    public string LaunchEnvironment { get; set; } = "";
    /// <summary>bash commands run in the project folder (in WSL) before and after each build.</summary>
    public string PreBuild { get; set; } = "";
    public string PostBuild { get; set; } = "";
    /// <summary>Tabs open in the Code view, in order, brought back when the project opens.</summary>
    public List<OpenFileState> OpenFiles { get; set; } = [];
}

/// <summary>A tab of the Code view: its file and caret.</summary>
public sealed class OpenFileState
{
    public string Path { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
}
