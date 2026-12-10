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
    public string LogFilter { get; set; } = "";
    /// <summary>Last Apple ID used to sign in (the password is never stored).</summary>
    public string AppleId { get; set; } = "";
    /// <summary>The ScreenCast xtool project (ios/ScreenCast), once found or chosen.</summary>
    public string ScreenCastPath { get; set; } = "";

    [JsonIgnore]
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iOSDevSetup");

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
