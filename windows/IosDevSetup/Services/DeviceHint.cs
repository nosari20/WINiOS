using IosDevSetup.Models;

namespace IosDevSetup.Services;

/// <summary>What the Device page tells about the device: the window shows it, and device commands from
/// the command line repeat it when they can't run.</summary>
public static class DeviceHint
{
    public enum Level { Info, Warning, Success }

    public static (Level Level, string Title, string Message) Of(EnvStatus s) => s switch
    {
        { AppleServiceInstalled: false } => (Level.Warning, "Apple Mobile Device Support is missing",
            "Install Apple Devices from the Environment checklist: its service talks to the device."),
        { Link: DeviceLink.Attached } => (Level.Warning, "Still passed through to WSL",
            "The old usbipd route stalls installs. Click Move to Windows in the toolbar."),
        { WrongDriver: true } => (Level.Warning, "Leftover generic driver",
            "It hides the device from Apple's service. Click Restore Apple driver."),
        { AppleServiceRunning: false } => (Level.Warning, "Apple's service is stopped", "Click Start Apple service."),
        { BridgeRunning: false } or { MuxAvailable: false } => (Level.Warning, "Ubuntu isn't linked to Apple's service",
            "Click Restart connection. " + s.BridgeMessage),
        { DeviceUdid: null } => (Level.Info, "Plug in your device", "Connect it with a cable and unlock it."),
        { DeviceReady: true } => (Level.Success, "Ready", "Build and run with F5 or the Run button in the toolbar."),
        _ => (Level.Warning, "Not trusted yet", "Unlock the device, click Pair and tap Trust on it. " + s.DeviceError),
    };

    /// <summary>Why the device can't be reached (not plugged in, not trusted...), as the Device page says it; null when it's ready.</summary>
    public static string? DeviceProblem(EnvStatus? s)
    {
        if (s == null) return "The setup status isn't known yet: try again in a moment.";
        if (!s.DeviceReady) { var (_, title, message) = Of(s); return $"{title}. {message}"; }
        return null;
    }

    /// <summary>Why the device's tools (screenshot, apps) can't run, as the Device page says it; null when they can.</summary>
    public static string? ToolsProblem(EnvStatus? s) =>
        DeviceProblem(s) ?? (s!.LauncherInstalled ? null : "pymobiledevice3 isn't installed (Environment > Build tools).");
}
