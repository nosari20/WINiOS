namespace IosDevSetup.Models;

/// <summary>An app installed on the device (from pymobiledevice3's app list).</summary>
public sealed partial class DeviceApp(string bundleId, string name, string version)
{
    public string BundleId { get; } = bundleId;
    public string Name { get; } = name;
    public string Version { get; } = version;
    public string Detail => Services.ScreenshotMode.Text(Version.Length > 0 ? $"{BundleId} · {Version}" : BundleId);

    /// <summary>The open project's app.</summary>
    public bool IsCurrent { get; set; }

    public Microsoft.UI.Xaml.Visibility CurrentVisibility =>
        IsCurrent ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>Signed with a free Apple ID by xtool: the bundle ID starts with XTL-&lt;team&gt;.</summary>
    public bool IsXtool => BundleId.StartsWith("XTL-", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="appBundleId"/> (as written in the project) is this app,
    /// also after a free account prefixed it ("XTL-TEAM.com.you.app").</summary>
    public bool Matches(string? appBundleId) => appBundleId is { Length: > 0 }
        && (BundleId == appBundleId || BundleId.EndsWith("." + appBundleId, StringComparison.Ordinal) && IsXtool);
}
