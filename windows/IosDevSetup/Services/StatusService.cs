using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using IosDevSetup.Models;
using Microsoft.Win32;

namespace IosDevSetup.Services;

/// <summary>Collects the state of WSL, the toolchain, Apple's service, the device and the project.</summary>
public static partial class StatusService
{
    public static string UsbipdExe { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "usbipd-win", "usbipd.exe");

    public static async Task<EnvStatus> CollectAsync(AppSettings settings)
    {
        var status = new EnvStatus();
        await Task.WhenAll(
            Task.Run(() => CollectWslAsync(status, settings.Distro)),
            Task.Run(() => CollectUsbipdAsync(status)),
            Task.Run(() => CollectFiles(status, settings))).ConfigureAwait(false);
        CollectWindowsDevice(status);
        CollectAppleService(status);
        return status;
    }

    // ------------------------------------------------------------------ WSL
    private static async Task CollectWslAsync(EnvStatus s, string distro)
    {
        var list = await ProcessRunner.CaptureAsync(Wsl.Exe, ["-l", "-q"], TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        s.WslAvailable = list.Ok;
        s.DistroPresent = list.Ok && list.Output
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(n => string.Equals(n, distro, StringComparison.OrdinalIgnoreCase));
        if (!s.DistroPresent) return;

        string script;
        try { script = Scripts.ExtractForWsl(Scripts.Status); }
        catch { return; }

        var result = await ProcessRunner.CaptureAsync(Wsl.Exe, ["-d", distro, "--", "bash", "-l", script],
            TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in result.Output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var i = line.IndexOf('=');
            if (i > 0) values[line[..i]] = line[(i + 1)..].Trim();
        }
        string? Get(string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

        s.WslUser = Get("user");
        s.Swift = Get("swift");
        s.Xtool = Get("xtool");
        s.Sdk = Get("sdk");
        s.Auth = Get("auth");
        s.AuthDetail = Get("auth_detail");
        s.IdeviceToolsInstalled = Get("idevice_tools") == "yes";
        s.PythonInstalled = Get("python3") == "yes";
        s.LauncherInstalled = Get("launcher") == "yes";
        s.MuxAvailable = Get("mux") == "yes";
        s.DeviceUdid = Get("dev_udid");
        s.DeviceName = Get("dev_name");
        s.DeviceModel = Get("dev_model");
        s.DeviceOs = Get("dev_os");
        s.DeviceError = Get("dev_error");
        s.DeveloperMode = Get("dev_devmode") switch { "true" => true, "false" => false, _ => null };
    }

    // ------------------------------------------------------------------ usbipd
    private static async Task CollectUsbipdAsync(EnvStatus s)
    {
        s.UsbipdInstalled = File.Exists(UsbipdExe);
        if (!s.UsbipdInstalled) return;

        var result = await ProcessRunner.CaptureAsync(UsbipdExe, ["state"], TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        var json = result.Output;
        var start = json.IndexOf('{');
        if (!result.Ok || start < 0)
        {
            s.UsbipdError = result.Output.Trim();
            return;
        }
        try
        {
            using var doc = JsonDocument.Parse(json[start..]);
            foreach (var device in doc.RootElement.GetProperty("Devices").EnumerateArray())
            {
                var instance = Str(device, "InstanceId");
                if (instance == null || !instance.StartsWith(@"USB\VID_05AC&", StringComparison.OrdinalIgnoreCase)) continue;
                var busId = Str(device, "BusId");
                if (busId == null) continue; // persisted but unplugged
                s.BusId = busId;
                s.DeviceDescription = Str(device, "Description");
                s.WindowsInstanceId = instance;
                s.Link = Str(device, "ClientIPAddress") != null ? DeviceLink.Attached
                       : Str(device, "PersistedGuid") != null ? DeviceLink.Shared
                       : DeviceLink.Windows;
                break;
            }
        }
        catch (Exception ex)
        {
            s.UsbipdError = ex.Message;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ------------------------------------------------------------------ Windows driver
    private static void CollectWindowsDevice(EnvStatus s)
    {
        var instance = s.WindowsInstanceId ?? FindAppleInstanceInRegistry();
        if (instance == null) return;
        s.WindowsInstanceId ??= instance;
        s.WindowsDevicePresent = IsDevicePresent(instance);
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance);
        if (key == null) return;
        s.WindowsDriver = key.GetValue("Service") as string;
        if (key.GetValue("Driver") is string driverKey)
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + driverKey);
            s.WindowsInf = cls?.GetValue("InfPath") as string;
        }
    }

    private static string? FindAppleInstanceInRegistry()
    {
        using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
        if (usb == null) return null;
        foreach (var name in usb.GetSubKeyNames())
        {
            if (!AppleParentRegex().IsMatch(name)) continue;
            using var dev = usb.OpenSubKey(name);
            foreach (var serial in dev?.GetSubKeyNames() ?? [])
            {
                var id = $@"USB\{name}\{serial}";
                if (IsDevicePresent(id)) return id;
            }
        }
        return null;
    }

    [GeneratedRegex(@"^VID_05AC&PID_[0-9A-F]{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex AppleParentRegex();

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    /// <summary>True when Windows currently has the device (CM_LOCATE_DEVNODE_NORMAL finds present nodes only).</summary>
    private static bool IsDevicePresent(string instanceId) => CM_Locate_DevNodeW(out _, instanceId, 0) == 0;

    // ------------------------------------------------------------------ Apple Mobile Device Service
    public const string AppleServiceName = "Apple Mobile Device Service";

    private static void CollectAppleService(EnvStatus s)
    {
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + AppleServiceName))
            s.AppleServiceInstalled = key != null;
        try
        {
            s.AppleServiceRunning = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Any(ep => ep.Port == UsbmuxBridge.ServicePort && IPAddress.IsLoopback(ep.Address));
        }
        catch { }
        s.BridgeRunning = UsbmuxBridge.Running;
        s.BridgeMessage = UsbmuxBridge.LastMessage;
    }

    // ------------------------------------------------------------------ files
    private static void CollectFiles(EnvStatus s, AppSettings settings)
    {
        // Xcode.xip: explicit choice first, then the newest one in Downloads.
        if (!string.IsNullOrEmpty(settings.XipPath) && File.Exists(settings.XipPath))
        {
            s.XipPath = settings.XipPath;
        }
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads))
        {
            try
            {
                s.XipPath ??= Directory.EnumerateFiles(downloads, "Xcode*.xip")
                    .OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                s.XipDownloading = Directory.EnumerateFiles(downloads)
                    .Any(f => PartialDownloadRegex().IsMatch(Path.GetFileName(f)));
            }
            catch { }
        }
        if (s.XipPath != null) s.XipBytes = new FileInfo(s.XipPath).Length;

        var project = settings.ProjectPath;
        if (string.IsNullOrWhiteSpace(project) || !Directory.Exists(project)) return;
        var package = Path.Combine(project, "Package.swift");
        s.ProjectValid = File.Exists(package);
        if (s.ProjectValid)
        {
            var match = PackageNameRegex().Match(File.ReadAllText(package));
            if (match.Success) s.ProductName = match.Groups[1].Value;
        }
        s.BundleId = ProjectFiles.ReadBundleId(project);
    }

    [GeneratedRegex(@"(?i)^(xcode.*\.(crdownload|part|download)|unconfirmed.*\.crdownload)$")]
    private static partial Regex PartialDownloadRegex();

    [GeneratedRegex(@"name:\s*""([^""]+)""")]
    private static partial Regex PackageNameRegex();
}
