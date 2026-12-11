using IosDevSetup.Models;

namespace IosDevSetup.Services;

/// <summary>The operations behind the buttons. Each writes progress to <c>log</c> (any thread)
/// and returns true on success. Confirmation dialogs are the caller's job.</summary>
public static class Actions
{
    public const string XcodeDownloadUrl = "https://developer.apple.com/download/all/?q=Xcode";

    private static AppSettings Settings => AppState.Current.Settings;
    private static string Distro => Settings.Distro;

    // ------------------------------------------------------------------ setup
    public static void InstallWsl(Action<string> log)
    {
        log("> wsl --install -d " + Distro + "   (new window; restart Windows if asked)");
        var psi = new System.Diagnostics.ProcessStartInfo(SystemPrograms.Cmd,
            $"/c \"\"{SystemPrograms.WslExe}\" --install -d {Distro} & echo. & pause\"") { UseShellExecute = true };
        System.Diagnostics.Process.Start(psi);
    }

    public static async Task<bool> InstallToolchainAsync(Action<string> log, CancellationToken ct = default)
    {
        var script = Scripts.ExtractForWsl(Scripts.Install);
        log("> System packages and xtool (as root)");
        var code = await Wsl.RunAsync(Distro, $"bash {Wsl.Quote(script)} root", log, user: "root", cancellationToken: ct);
        if (code != 0) { log($"Failed (exit code {code})."); return false; }
        log("> Swift toolchain (as the default user)");
        code = await Wsl.RunAsync(Distro, $"bash {Wsl.Quote(script)} user", log, cancellationToken: ct);
        log(code == 0 ? "Build tools installed." : $"Failed (exit code {code}).");
        return code == 0;
    }

    /// <summary>Apple Devices (Microsoft Store) brings Apple Mobile Device Support, the Windows
    /// service that owns the iPad or iPhone.</summary>
    public static void GetAppleDevices(Action<string> log)
    {
        log("Opening Apple Devices in the Microsoft Store. Install it, then click Check again.");
        Ui.Open("ms-windows-store://pdp/?ProductId=9NP83LWLPZ9K");
    }

    public static Task<bool> StartAppleServiceAsync(Action<string> log)
    {
        log($"> Start {StatusService.AppleServiceName} (administrator)");
        var name = Elevation.PsQuote(StatusService.AppleServiceName);
        return Elevation.RunPowerShellAsync(
            $"Set-Service -Name {name} -StartupType Automatic; Start-Service -Name {name}", log);
    }

    public static async Task<bool> InstallSdkAsync(string xipPath, Action<string> log, CancellationToken ct = default)
    {
        if (Wsl.TryToWslPath(xipPath) is not { } path)
        {
            log($"{xipPath} can't be reached from {Distro} in WSL: copy the .xip to a folder on a drive (C:\\...).");
            return false;
        }
        log($"> xtool sdk install {path}   (takes several minutes)");
        var code = await Wsl.RunAsync(Distro, $"xtool sdk install {Wsl.Quote(path)}", log, cancellationToken: ct);
        log(code == 0 ? "iOS SDK installed." : $"Failed (exit code {code}). If the .xip is incomplete, download it again.");
        return code == 0;
    }

    public static void SignIn(Action<string> log, string? mode = null)
    {
        log("> xtool auth login   (in a new window: answer the questions there)");
        Wsl.OpenTerminal(Distro, mode == null ? "xtool auth login" : $"xtool auth login --mode {mode}");
    }

    public static async Task<bool> SignOutAsync(Action<string> log)
    {
        log("> xtool auth logout");
        return await Wsl.RunAsync(Distro, "xtool auth logout", log) == 0;
    }

    // ------------------------------------------------------------------ device
    // Windows keeps the device (Apple Mobile Device Service); WSL reaches it through UsbmuxBridge.
    // The old route, usbipd passing the device into WSL, stalls app installs (xtool issue #19).

    /// <summary>Takes the device back from WSL (old usbipd route) so Apple's service sees it.</summary>
    public static async Task<bool> ReleaseFromWslAsync(EnvStatus status, Action<string> log)
    {
        if (status.BusId != null && status.Link == DeviceLink.Attached)
        {
            log($"> usbipd detach --busid {status.BusId}");
            await ProcessRunner.RunAsync(StatusService.UsbipdExe, ["detach", "--busid", status.BusId], log);
        }
        RestartBridge(log);
        log("The device is back on Windows. Apple's service handles it now.");
        return true;
    }

    public static void RestartBridge(Action<string> log)
    {
        log("> Restarting the link from Ubuntu to Apple's service");
        UsbmuxBridge.Restart(Distro);
    }

    public static async Task<bool> PairAsync(Action<string> log)
    {
        log("> idevicepair pair   (unlock the device and tap Trust)");
        var code = await Wsl.RunAsync(Distro, "idevicepair pair", log);
        return code == 0;
    }

    public static Task<bool> RestoreAppleDriverAsync(EnvStatus status, Action<string> log)
    {
        if (status.WindowsInstanceId == null || !status.WindowsDevicePresent)
        {
            log("Windows can't see the device right now (attached to WSL or unplugged).");
            return Task.FromResult(false);
        }
        var cmd = $"pnputil /remove-device {Elevation.PsQuote(status.WindowsInstanceId)}";
        if (status.WindowsInf?.StartsWith("oem", StringComparison.OrdinalIgnoreCase) == true)
            cmd += $"; pnputil /delete-driver {status.WindowsInf} /uninstall /force";
        cmd += "; pnputil /scan-devices";
        if (status.AppleServiceInstalled)
            cmd += $"; Start-Sleep -Seconds 3; Start-Service -Name {Elevation.PsQuote(StatusService.AppleServiceName)}";
        log("> Restore Apple driver (administrator)");
        return Elevation.RunPowerShellAsync(cmd, log);
    }

    // ------------------------------------------------------------------ build
    /// <summary>Makes sure WSL can reach a trusted device, fixing what can be fixed on the way.</summary>
    public static async Task<bool> EnsureDeviceAsync(Action<string> log)
    {
        await AppState.Current.RefreshNowAsync();
        var s = AppState.Current.Status;
        if (s == null) return false;
        if (!s.AppleServiceInstalled)
        {
            log("Apple Mobile Device Support is missing: install Apple Devices from the Environment checklist.");
            return false;
        }
        var changed = false;
        if (s.Link == DeviceLink.Attached)
        {
            await ReleaseFromWslAsync(s, log);
            changed = true;
        }
        if (s.WrongDriver)
        {
            log("The device uses a leftover generic driver: use Restore Apple driver in the Device view.");
            return false;
        }
        if (!s.AppleServiceRunning)
        {
            if (!await StartAppleServiceAsync(log)) return false;
            changed = true;
        }
        if (!changed && !s.BridgeRunning)
        {
            RestartBridge(log);
            changed = true;
        }
        if (changed)
        {
            await Task.Delay(3000);
            await AppState.Current.RefreshNowAsync();
            s = AppState.Current.Status!;
        }
        if (s.DeviceReady) return true;
        log(s.DeviceUdid == null
            ? "No device found. Plug it in with a cable and unlock it."
            : "The device doesn't trust this computer yet: unlock it, then Pair. " + s.DeviceError);
        return false;
    }

    /// <summary>Opens the project's app on the device (Scripts/launch-app.sh, with pymobiledevice3).
    /// Returns null once it is open, otherwise why it couldn't be opened.</summary>
    /// <param name="optionsOverride">Launch options for this launch only (the command line's, from
    /// <see cref="Services.LaunchOptions.FromOneShot"/>) instead of the saved Run options; null: the saved ones.</param>
    public static Task<string?> LaunchAppAsync(string projectPath, Action<string> log, CancellationToken ct = default,
        string? optionsOverride = null)
    {
        string options;
        try { options = optionsOverride ?? LaunchOptions(projectPath); }
        catch (FormatException ex)
        {
            log(ex.Message);
            return Task.FromResult<string?>(ex.Message.TrimEnd('.'));
        }
        return RunLauncherAsync("launch", "Open", ProjectFiles.ReadBundleId(projectPath), log, ct, options);
    }

    /// <summary>
    /// The launch arguments and environment of the project (Project settings > Run), as arguments of
    /// launch-app.sh: "--env 'KEY=value'"..., the managed app configuration, then the arguments as typed
    /// (shell syntax: quotes work; a hand-typed -com.apple.configuration.managed comes last and wins).
    /// Throws <see cref="FormatException"/> when the managed configuration file can't be passed.
    /// </summary>
    public static string LaunchOptions(string projectPath)
    {
        var prefs = AppState.Current.Settings.For(projectPath);
        return Services.LaunchOptions.FromSaved(prefs.LaunchEnvironment, ManagedConfigArgument(projectPath), prefs.LaunchArguments);
    }

    /// <summary>
    /// The managed app configuration of the project (Project settings > Run) as a launch argument, read from its
    /// file now; null when none is set or it is switched off. Throws <see cref="ManagedConfigException"/> naming the
    /// file and why it can't be passed (missing, unreadable, not a plist with a dictionary at the top, too long).
    /// </summary>
    public static string? ManagedConfigArgument(string projectPath)
    {
        var prefs = AppState.Current.Settings.For(projectPath);
        if (!prefs.ManagedConfigOn || prefs.ManagedConfigPath.Trim().Length == 0) return null;
        var path = prefs.ManagedConfigPath.Trim();
        try
        {
            path = ManagedConfig.ResolvePath(projectPath, path);
            return ManagedConfig.Argument(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ManagedConfigException(path, "it doesn't exist.", ex);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            throw new ManagedConfigException(path, ex.Message, ex);
        }
    }

    /// <summary>
    /// Opens the project's app and streams its stdout and stderr (print()) to <paramref name="onLine"/>
    /// until it quits or <paramref name="ct"/> is cancelled. Lines "@@pid N name" (opened) and
    /// "@@exited N" (it quit) come from the script. Returns the exit code of the script.
    /// </summary>
    /// <param name="optionsOverride">Launch options for this launch only instead of the saved Run options (see
    /// <see cref="LaunchAppAsync"/>); null: the saved ones.</param>
    public static Task<int> LaunchWithConsoleAsync(string projectPath, Action<string> onLine, CancellationToken ct,
        string? optionsOverride = null)
    {
        var bundleId = ProjectFiles.ReadBundleId(projectPath);
        if (string.IsNullOrEmpty(bundleId)) { onLine("xtool.yml has no bundleID."); return Task.FromResult(1); }
        var script = Scripts.ExtractForWsl(Scripts.Launch);
        var options = optionsOverride ?? LaunchOptions(projectPath);
        return Wsl.RunAsync(Distro, $"bash {Wsl.Quote(script)} console {Wsl.Quote(bundleId)} {options}", onLine,
            user: "root", cancellationToken: ct);
    }

    /// <summary>Closes the project's app and its extensions on the device, if running, before it is
    /// installed again: iOS doesn't replace an app opened from here (or broadcasting), and the install
    /// would wait forever. Returns null when done (or nothing to close), otherwise why not.</summary>
    public static Task<string?> StopAppAsync(string projectPath, Action<string> log, CancellationToken ct = default)
        => RunLauncherAsync("stop", "Close", ProjectFiles.ReadBundleId(projectPath), log, ct);

    /// <summary>Opens any installed app by bundle ID (xtool's XTL-... prefix is matched too).</summary>
    public static Task<string?> LaunchBundleAsync(string bundleId, Action<string> log, CancellationToken ct = default)
        => RunLauncherAsync("launch", "Open", bundleId, log, ct);

    /// <summary>Closes any installed app and its extensions by bundle ID.</summary>
    public static Task<string?> StopBundleAsync(string bundleId, Action<string> log, CancellationToken ct = default)
        => RunLauncherAsync("stop", "Close", bundleId, log, ct);

    private static async Task<string?> RunLauncherAsync(string mode, string verb, string? bundleId,
        Action<string> log, CancellationToken ct, string options = "")
    {
        if (string.IsNullOrEmpty(bundleId)) return "xtool.yml has no bundleID";
        if (AppState.Current.Status?.LauncherInstalled == false)
            return "pymobiledevice3 isn't installed (Environment > Build tools)";

        var script = Scripts.ExtractForWsl(Scripts.Launch);
        log($"> {verb} {bundleId} on the device");
        string? last = null;
        var code = await Wsl.RunAsync(Distro, $"bash {Wsl.Quote(script)} {mode} {Wsl.Quote(bundleId)} {options}", line =>
        {
            if (!string.IsNullOrWhiteSpace(line)) last = line.Trim();
            log(line);
        }, user: "root", cancellationToken: ct);
        if (code == 0) return null;
        return last switch
        {
            null => $"exit code {code}",
            _ when last.Contains("DeveloperMode", StringComparison.OrdinalIgnoreCase)
                   || last.Contains("developer mode", StringComparison.OrdinalIgnoreCase)
                => "Developer Mode is off (Settings > Privacy & Security on the device)",
            _ when last.Contains("trust", StringComparison.OrdinalIgnoreCase)
                => "trust your Apple ID on the device first (Settings > General > VPN & Device Management)",
            _ when last.Contains("lock", StringComparison.OrdinalIgnoreCase) => "unlock the device and try again",
            _ => last.TrimEnd('.'),
        };
    }

    // ------------------------------------------------------------------ project
    /// <summary>Creates an xtool project (Package.swift, xtool.yml, a SwiftUI app) in parent\name and
    /// sets its bundle ID. Returns the project folder, or null on failure.</summary>
    /// <param name="template">"app": xtool's SwiftUI app. "tests": the same plus a Core library with a test
    /// target, which `swift test` can run in WSL (the app's SwiftUI code is left out of Linux builds).</param>
    /// <param name="initGit">Make it a git repository, with a .gitignore for the build folders.</param>
    public static async Task<string?> NewProjectAsync(string parent, string name, string bundleId,
        Action<string> log, string template, bool initGit, CancellationToken ct = default)
    {
        var folder = await NewProjectAsync(parent, name, bundleId, log, ct);
        if (folder == null) return null;
        if (template == "tests")
        {
            ProjectTemplates.AddTestedCore(folder, name);
            log($"Added {name}Core (logic to test) and {name}CoreTests; Product > Test runs them.");
        }
        if (initGit)
        {
            File.WriteAllText(Path.Combine(folder, ".gitignore"), ProjectTemplates.GitIgnore);
            var code = await Wsl.RunAsync(Distro, "git init -q && echo 'git repository created.'", log, folder, cancellationToken: ct);
            if (code != 0) log("git init failed: is git installed in WSL? (sudo apt install git)");
        }
        return folder;
    }

    public static async Task<string?> NewProjectAsync(string parent, string name, string bundleId,
        Action<string> log, CancellationToken ct = default)
    {
        if (ProjectInit.NameError(name) is { } bad) { log(bad); return null; }
        var folder = Path.Combine(parent, name);
        if (Directory.Exists(folder)) { log($"{folder} already exists."); return null; }
        log($"> xtool new {name} --skip-setup");
        var code = await Wsl.RunAsync(Distro, $"exec xtool new {Wsl.Quote(name)} --skip-setup", log, parent, cancellationToken: ct);
        if (code != 0 || !File.Exists(Path.Combine(folder, "Package.swift")))
        {
            log($"Failed (exit code {code}).");
            return null;
        }
        ProjectFiles.WriteBundleId(folder, bundleId);
        log($"Bundle ID set to {bundleId}.");
        return folder;
    }

    /// <summary>The folder can become a project in place: it holds only what a fresh clone has.</summary>
    public static bool CanInitIn(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                && ProjectInit.BlockingEntries(Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e))).Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Makes <paramref name="folder"/>, empty or a fresh clone (<see cref="ProjectInit.BlockingEntries"/>),
    /// an xtool project in place: xtool new in a temporary folder under the data folder, the bundle ID and
    /// the template applied there, then its files copied in without overwriting (a README is kept; a
    /// .gitignore gets the missing lines). <paramref name="initGit"/> runs git init only without .git.
    /// </summary>
    public static async Task<bool> InitProjectAsync(string folder, string name, string bundleId,
        Action<string> log, string template, bool initGit, CancellationToken ct = default)
    {
        if (ProjectInit.NameError(name) is { } badName) { log(badName); return false; }
        if (!Directory.Exists(folder)) { log($"{folder} doesn't exist."); return false; }
        var blocking = ProjectInit.BlockingEntries(Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)));
        if (blocking.Count > 0) { log(ProjectInit.BlockingMessage(blocking)); return false; }

        var temp = Directory.CreateDirectory(Path.Combine(AppSettings.DataDir, "new-project", Guid.NewGuid().ToString("N")[..12])).FullName;
        try
        {
            log($"> xtool new {name} --skip-setup   (in a temporary folder, then copied in)");
            var code = await Wsl.RunAsync(Distro, $"exec xtool new {Wsl.Quote(name)} --skip-setup", log, temp, cancellationToken: ct);
            var created = Path.Combine(temp, name);
            if (code != 0 || !File.Exists(Path.Combine(created, "Package.swift")))
            {
                log($"Failed (exit code {code}).");
                return false;
            }
            ProjectFiles.WriteBundleId(created, bundleId);
            log($"Bundle ID set to {bundleId}.");
            if (template == "tests")
            {
                ProjectTemplates.AddTestedCore(created, name);
                log($"Added {name}Core (logic to test) and {name}CoreTests; Product > Test runs them.");
            }

            var hadGit = Path.Exists(Path.Combine(folder, ".git"));
            CopyWithoutOverwriting(created, folder, log);
            var gitignore = Path.Combine(folder, ".gitignore");
            if (initGit || hadGit)
                File.WriteAllText(gitignore, ProjectInit.MergeGitignore(File.Exists(gitignore) ? File.ReadAllText(gitignore) : null, ProjectTemplates.GitIgnore));
            if (initGit && hadGit) log("Already a git repository: git init skipped.");
            else if (initGit)
            {
                var git = await Wsl.RunAsync(Distro, "git init -q && echo 'git repository created.'", log, folder, cancellationToken: ct);
                if (git != 0) log("git init failed: is git installed in WSL? (sudo apt install git)");
            }
            return true;
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // xtool's new project into the folder: what is already there stays (only allowed names can be).
    private static void CopyWithoutOverwriting(string from, string to, Action<string> log)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(from))
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(to, name);
            if (name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                File.WriteAllText(target, ProjectInit.MergeGitignore(File.ReadAllText(target), File.ReadAllText(entry)));
                log("Added xtool's missing lines to your .gitignore.");
            }
            else if (Path.Exists(target)) log($"Kept your {name}.");
            else if (Directory.Exists(entry)) CopyFolder(entry, target);
            else File.Copy(entry, target);
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.EnumerateDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    /// <summary>Deletes the build output (.build and xtool) of a project, so the next build starts over.</summary>
    public static async Task<bool> CleanAsync(string projectPath, Action<string> log, CancellationToken ct = default)
    {
        log("> rm -rf .build xtool");
        var code = await Wsl.RunAsync(Distro, "rm -rf -- .build xtool", log, projectPath, cancellationToken: ct);
        log(code == 0 ? "Build folder removed." : $"Failed (exit code {code}).");
        return code == 0;
    }

    /// <summary>Opens an Ubuntu terminal in a folder (the project), for commands of your own: a Windows
    /// Terminal tab when it's installed, else a console window.</summary>
    public static void OpenTerminalIn(string? folder)
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
        // wt reads ";" as "next command": a folder name with one goes to the plain console instead.
        if (File.Exists(wt) && folder?.Contains(';') != true)
        {
            try
            {
                var tab = new System.Diagnostics.ProcessStartInfo(wt) { UseShellExecute = false };
                foreach (var arg in new[] { "new-tab", "--title", Directory.Exists(folder) ? Path.GetFileName(folder!) : Distro, Wsl.Exe, "-d", Distro })
                    tab.ArgumentList.Add(arg);
                if (Directory.Exists(folder))
                {
                    tab.ArgumentList.Add("--cd");
                    tab.ArgumentList.Add(Wsl.CdArgument(folder!, Distro));
                }
                System.Diagnostics.Process.Start(tab)?.Dispose();
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // fall back to a console window
            }
        }
        var psi = new System.Diagnostics.ProcessStartInfo(Wsl.Exe) { UseShellExecute = false, CreateNoWindow = false };
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(Distro);
        if (Directory.Exists(folder))
        {
            psi.ArgumentList.Add("--cd");
            psi.ArgumentList.Add(Wsl.CdArgument(folder!, Distro));
        }
        System.Diagnostics.Process.Start(psi)?.Dispose();
    }

    // ------------------------------------------------------------------ device tools
    /// <summary>Apps installed by the user (not Apple's), sorted by name. Null on failure.</summary>
    public static async Task<List<DeviceApp>?> ListAppsAsync(Action<string> log, CancellationToken ct = default)
    {
        var apps = new List<DeviceApp>();
        var other = new List<string>();
        var code = await RunDeviceToolAsync("apps", line =>
        {
            var parts = line.Split('\t');
            if (parts.Length == 3) apps.Add(new DeviceApp(parts[0], parts[1], parts[2]));
            else if (!string.IsNullOrWhiteSpace(line)) other.Add(line);
        }, ct);
        if (code == 0) return apps;
        foreach (var line in other) log(line);
        log($"Couldn't list the apps (exit code {code}).");
        return null;
    }

    public static async Task<bool> UninstallAsync(string bundleId, Action<string> log, CancellationToken ct = default)
    {
        log($"> Uninstall {bundleId}");
        return await RunDeviceToolAsync($"uninstall {Wsl.Quote(bundleId)}", log, ct) == 0;
    }

    /// <summary>Copies crash reports into a Windows folder (only those whose name matches, if given).</summary>
    public static async Task<bool> PullCrashesAsync(string folder, string? match, Action<string> log, CancellationToken ct = default)
    {
        log("> Copy crash reports from the device");
        var args = $"crashes {Wsl.Quote(Wsl.ToWslPath(folder))}";
        if (!string.IsNullOrEmpty(match)) args += " " + Wsl.Quote(match);
        return await RunDeviceToolAsync(args, log, ct) == 0;
    }

    /// <summary>
    /// Provisioning profiles on the device: the app ID they sign ("TEAM.XTL-ID.com.you.app") and when
    /// they expire (UTC). A free Apple ID's profiles last 7 days; then the app stops opening. Null on failure.
    /// </summary>
    public static async Task<List<DeviceProfile>?> ListProfilesAsync(CancellationToken ct = default)
    {
        var profiles = new List<DeviceProfile>();
        var code = await RunDeviceToolAsync("profiles", line =>
        {
            if (DeviceProfile.Parse(line) is { } p) profiles.Add(p);
        }, ct);
        return code == 0 ? profiles : null;
    }

    /// <summary>When the newest profile signing <paramref name="bundleId"/> expires (UTC), or null.</summary>
    public static DateTime? ExpiryFor(IEnumerable<DeviceProfile> profiles, string bundleId) =>
        profiles.Where(p => p.AppId.EndsWith("." + bundleId, StringComparison.Ordinal))
            .Select(p => (DateTime?)p.ExpiresUtc).Max();

    /// <summary>Saves a PNG of the device screen. Needs the developer disk image, mounted on the way.</summary>
    public static async Task<bool> ScreenshotAsync(string file, Action<string> log, CancellationToken ct = default)
    {
        log("> Screenshot");
        return await RunDeviceToolAsync($"screenshot {Wsl.Quote(Wsl.ToWslPath(file))}", log, ct) == 0;
    }

    private static Task<int> RunDeviceToolAsync(string args, Action<string> log, CancellationToken ct)
    {
        if (AppState.Current.Status?.LauncherInstalled == false)
        {
            log("pymobiledevice3 isn't installed (Environment > Build tools).");
            return Task.FromResult(3);
        }
        var script = Scripts.ExtractForWsl(Scripts.DeviceTools);
        return Wsl.RunAsync(Distro, $"bash {Wsl.Quote(script)} {args}", log, user: "root", cancellationToken: ct);
    }

    // ------------------------------------------------------------------ tests
    /// <summary>Runs `swift test` in the project folder, for the targets that build on Linux.</summary>
    /// <param name="filter">Only the tests matching this (swift test --filter: a regex on Suite.test).</param>
    public static Task<int> RunSwiftTestAsync(string projectPath, Action<string> log, CancellationToken ct, string? filter = null)
    {
        var args = string.IsNullOrEmpty(filter) ? "" : " --filter " + Wsl.Quote(filter);
        log("> swift test" + args);
        return Wsl.RunAsync(Distro, "export NO_COLOR=1 TERM=dumb COLUMNS=200; exec swift test" + args, log, projectPath, cancellationToken: ct);
    }

    // ------------------------------------------------------------------ xtool
    /// <summary>Runs xtool in the project folder (the open project unless another is given).</summary>
    public static Task<int> RunXtoolAsync(string arguments, Action<string> log, CancellationToken ct, string? projectPath = null)
    {
        log($"> xtool {arguments}");
        return Wsl.RunAsync(Distro, "exec xtool " + arguments, log, projectPath ?? Settings.ProjectPath, cancellationToken: ct);
    }
}

/// <summary>The managed app configuration file (Project settings > Run) can't be passed to the app.</summary>
public sealed class ManagedConfigException(string path, string reason, Exception? inner)
    : FormatException($"The managed configuration file {path} can't be used: {reason}", inner)
{
    public string FilePath { get; } = path;
    public string Reason { get; } = reason;
}
