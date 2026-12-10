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
    /// <summary>Show the device log, filtered to the app, once Run has opened it.</summary>
    public bool LogOnRun { get; set; } = true;

    // Window layout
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

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
}
