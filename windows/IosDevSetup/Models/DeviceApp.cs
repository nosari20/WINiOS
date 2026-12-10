namespace IosDevSetup.Models;

/// <summary>An app installed on the device (from pymobiledevice3's app list).</summary>
public sealed partial class DeviceApp(string bundleId, string name, string version)
{
    public string BundleId { get; } = bundleId;
    public string Name { get; } = name;
    public string Version { get; } = version;
    public string Detail => Version.Length > 0 ? $"{BundleId} · {Version}" : BundleId;
}
