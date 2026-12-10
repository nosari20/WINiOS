namespace IosDevSetup.Services;

/// <summary>Shell and Python scripts embedded in the exe, written to disk so WSL can run them.</summary>
public static class Scripts
{
    public const string Status = "wsl-status.sh";
    public const string Install = "wsl-install.sh";
    public const string Bridge = "usbmux-bridge.py";
    public const string Launch = "launch-app.sh";
    public const string DeviceTools = "device-tools.sh";

    private static readonly string Dir = Path.Combine(AppSettings.DataDir, "scripts");

    public static string FolderPath => Dir;

    /// <summary>Writes the script and returns its path as seen from WSL.</summary>
    public static string ExtractForWsl(string name)
    {
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, name);
        using (var source = typeof(Scripts).Assembly.GetManifestResourceStream(name)
                            ?? throw new InvalidOperationException($"Missing embedded script {name}"))
        using (var target = File.Create(path))
        {
            source.CopyTo(target);
        }
        return Wsl.ToWslPath(path);
    }
}
