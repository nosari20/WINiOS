namespace IosDevSetup.Models;

public enum DeviceLink
{
    None,       // no Apple device seen by usbipd
    Windows,    // plugged in, Windows uses it, not shared
    Shared,     // shared with WSL (bound), not attached
    Attached,   // attached to WSL
}

/// <summary>A snapshot of everything the setup depends on.</summary>
public sealed class EnvStatus
{
    public DateTime CheckedAt { get; init; } = DateTime.Now;

    // WSL
    public bool WslAvailable { get; set; }
    public bool DistroPresent { get; set; }
    public string? WslUser { get; set; }
    public string? Swift { get; set; }
    public string? Xtool { get; set; }
    public bool IdeviceToolsInstalled { get; set; }
    public bool PythonInstalled { get; set; }
    /// <summary>pymobiledevice3, which opens apps on the device after install (launch-app.sh).</summary>
    public bool LauncherInstalled { get; set; }
    /// <summary>/var/run/usbmuxd exists in WSL (served by the app's bridge).</summary>
    public bool MuxAvailable { get; set; }
    public string? Sdk { get; set; }
    public string? Auth { get; set; }
    /// <summary>"Apple ID: x;Team ID: y;Token expiry: z" from xtool auth status.</summary>
    public string? AuthDetail { get; set; }

    public bool SdkInstalled => !string.IsNullOrEmpty(Sdk) && !Sdk.Contains("not installed", StringComparison.OrdinalIgnoreCase);
    public bool SignedIn => Auth?.StartsWith("Logged in", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Who is signed in, for display.</summary>
    public string AuthSummary => SignedIn
        ? (string.IsNullOrEmpty(AuthDetail) ? "Signed in." : "Signed in · " + AuthDetail.Replace(";", " · "))
        : Auth == null ? "Unknown (build tools missing)." : Auth.StartsWith("Logged out", StringComparison.OrdinalIgnoreCase) ? "Signed out." : Auth;
    /// <summary>One field of xtool's auth status, e.g. "Apple ID", "Team ID", "Token expiry".</summary>
    public string? AuthField(string name) => AuthDetail?.Split(';')
        .Select(part => part.Split(": ", 2))
        .FirstOrDefault(kv => kv.Length == 2 && kv[0].Trim() == name)?[1].Trim();

    public bool ToolchainReady => !string.IsNullOrEmpty(Swift) && !string.IsNullOrEmpty(Xtool)
                                  && IdeviceToolsInstalled && PythonInstalled && LauncherInstalled;

    // Apple Mobile Device Service on Windows owns the device; the bridge lets WSL reach it.
    public bool AppleServiceInstalled { get; set; }
    public bool AppleServiceRunning { get; set; }
    public bool BridgeRunning { get; set; }
    public string? BridgeMessage { get; set; }

    // Device as seen from WSL, through the bridge
    public string? DeviceUdid { get; set; }
    public string? DeviceName { get; set; }
    public string? DeviceModel { get; set; }
    public string? DeviceOs { get; set; }
    public string? DeviceError { get; set; }
    /// <summary>iOS Developer Mode (needed to open apps you install); null when unknown.</summary>
    public bool? DeveloperMode { get; set; }
    public bool DeviceReady => !string.IsNullOrEmpty(DeviceName);

    // Windows side. usbipd is only checked to undo the old route (device attached to WSL).
    public bool UsbipdInstalled { get; set; }
    public string? UsbipdError { get; set; }
    public DeviceLink Link { get; set; }
    public string? BusId { get; set; }
    public string? DeviceDescription { get; set; }
    public string? WindowsInstanceId { get; set; }
    public bool WindowsDevicePresent { get; set; }
    public string? WindowsDriver { get; set; }
    public string? WindowsInf { get; set; }
    /// <summary>A leftover generic WinUSB driver hides the device from Apple's service.</summary>
    public bool WrongDriver => WindowsDevicePresent && string.Equals(WindowsDriver, "WinUSB", StringComparison.OrdinalIgnoreCase);

    // Files
    public string? XipPath { get; set; }
    public long XipBytes { get; set; }
    public bool XipDownloading { get; set; }
    public bool ProjectValid { get; set; }
    public string? BundleId { get; set; }
    public string? ProductName { get; set; }

    public string DeviceTitle => DeviceName ?? DeviceDescription ?? "No device";
}
