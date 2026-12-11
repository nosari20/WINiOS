using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>settings.json holds per-project build scripts, launch arguments and recent projects: a file
/// that can't be read must not silently turn into the defaults and be written over.</summary>
public sealed class AppSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("settings-").FullName;
    private string SettingsFile => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Device_pane_is_closed_and_480_wide_by_default()
    {
        var fresh = new AppSettings();
        Assert.False(fresh.DeviceVisible);
        Assert.Equal(480, fresh.DeviceWidth);

        new AppSettings { DeviceVisible = true, DeviceWidth = 333 }.Save(SettingsFile);
        var loaded = AppSettings.Load(SettingsFile, out _);

        Assert.True(loaded.DeviceVisible);
        Assert.Equal(333, loaded.DeviceWidth);
    }

    [Fact]
    public void Command_line_touch_is_allowed_by_default_and_saved()
    {
        Assert.True(new AppSettings().AllowCliTouch);
        // An older settings file, without it, allows it too.
        File.WriteAllText(SettingsFile, "{}");
        Assert.True(AppSettings.Load(SettingsFile, out _).AllowCliTouch);

        new AppSettings { AllowCliTouch = false }.Save(SettingsFile);
        Assert.False(AppSettings.Load(SettingsFile, out _).AllowCliTouch);
    }

    [Fact]
    public void Managed_config_is_on_by_default_and_saved()
    {
        var fresh = new ProjectPrefs();
        Assert.Equal("", fresh.ManagedConfigPath);
        Assert.True(fresh.ManagedConfigOn);

        var settings = new AppSettings();
        var prefs = settings.For(@"C:\src\App");
        prefs.ManagedConfigPath = @"Config\ManagedAppConfig.plist";
        prefs.ManagedConfigOn = false;
        settings.Save(SettingsFile);
        var loaded = AppSettings.Load(SettingsFile, out _).For(@"C:\src\App");

        Assert.Equal(@"Config\ManagedAppConfig.plist", loaded.ManagedConfigPath);
        Assert.False(loaded.ManagedConfigOn);
    }

    [Fact]
    public void Settings_from_older_versions_with_removed_keys_still_load()
    {
        // ScreenCastPath was saved until the ScreenCast app was removed.
        File.WriteAllText(SettingsFile, """{ "Distro": "Debian", "ScreenCastPath": "C:\\src\\ios\\ScreenCast" }""");

        var loaded = AppSettings.Load(SettingsFile, out var problem);

        Assert.Equal("Debian", loaded.Distro);
        Assert.Null(problem);
    }

    [Fact]
    public void Saved_settings_are_read_back()
    {
        new AppSettings { Distro = "Debian" }.Save(SettingsFile);

        var loaded = AppSettings.Load(SettingsFile, out var problem);

        Assert.Equal("Debian", loaded.Distro);
        Assert.Null(problem);
    }

    [Fact]
    public void No_file_yet_gives_the_defaults_quietly()
    {
        var loaded = AppSettings.Load(SettingsFile, out var problem);

        Assert.Equal("Ubuntu", loaded.Distro);
        Assert.Null(problem);
    }

    [Fact]
    public void An_unreadable_file_is_kept_aside_and_reported()
    {
        const string broken = "{ \"Distro\": \"Deb";
        File.WriteAllText(SettingsFile, broken);

        var loaded = AppSettings.Load(SettingsFile, out var problem);

        Assert.Equal("Ubuntu", loaded.Distro);
        Assert.NotNull(problem);
        Assert.Contains("settings.json.bad", problem);
        Assert.Equal(broken, File.ReadAllText(SettingsFile + ".bad"));
    }

    [Fact]
    public void The_previous_copy_is_used_when_the_file_is_unreadable()
    {
        new AppSettings { Distro = "First" }.Save(SettingsFile);
        new AppSettings { Distro = "Second" }.Save(SettingsFile);
        File.WriteAllText(SettingsFile, "");   // cut short, by a crash or a full disk

        var loaded = AppSettings.Load(SettingsFile, out var problem);

        Assert.Equal("First", loaded.Distro);
        Assert.NotNull(problem);
        Assert.Contains("previous copy", problem);
    }

    [Fact]
    public void Saving_replaces_the_file_whole_and_keeps_the_previous_copy()
    {
        new AppSettings { Distro = "First" }.Save(SettingsFile);
        new AppSettings { Distro = "Second" }.Save(SettingsFile);

        Assert.Equal(["settings.json", "settings.json.bak"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order());
        Assert.Equal("Second", AppSettings.Load(SettingsFile, out _).Distro);
        Assert.Contains("\"First\"", File.ReadAllText(SettingsFile + ".bak"));
    }
}
