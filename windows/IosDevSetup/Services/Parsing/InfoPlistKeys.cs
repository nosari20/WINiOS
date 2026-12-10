using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>A privacy usage-description key (NS...UsageDescription) and a short name for it.</summary>
public sealed record UsageDescriptionKey(string Key, string Name);

/// <summary>One entry of CFBundleURLTypes.</summary>
public sealed record UrlType(string? Name, IReadOnlyList<string> Schemes, string? Role = null);

/// <summary>A common entitlement: key, short name, value type, and what xtool's signing does with it.</summary>
public sealed record EntitlementKey(string Key, string Name, PlistKind Kind, CapabilitySupport Support);

/// <summary>
/// Typed access to the Info.plist keys the project settings edit. xtool generates an Info.plist and
/// merges the project's infoPath file over it (top-level keys replace), so a key that is absent here
/// keeps xtool's default.
/// </summary>
public static partial class InfoPlistKeys
{
    public const string DisplayName = "CFBundleDisplayName";
    public const string ShortVersion = "CFBundleShortVersionString";
    public const string BuildVersion = "CFBundleVersion";
    public const string Orientations = "UISupportedInterfaceOrientations";
    public const string OrientationsIpad = "UISupportedInterfaceOrientations~ipad";
    public const string LaunchScreen = "UILaunchScreen";
    public const string UrlTypes = "CFBundleURLTypes";
    public const string UrlName = "CFBundleURLName";
    public const string UrlSchemes = "CFBundleURLSchemes";
    public const string UrlRole = "CFBundleTypeRole";

    // UILaunchScreen keys
    public const string LaunchColorName = "UIColorName";
    public const string LaunchImageName = "UIImageName";
    public const string LaunchImageRespectsSafeArea = "UIImageRespectsSafeAreaInsets";

    public const string Portrait = "UIInterfaceOrientationPortrait";
    public const string PortraitUpsideDown = "UIInterfaceOrientationPortraitUpsideDown";
    public const string LandscapeLeft = "UIInterfaceOrientationLandscapeLeft";
    public const string LandscapeRight = "UIInterfaceOrientationLandscapeRight";

    public static IReadOnlyList<string> AllOrientations { get; } = [Portrait, PortraitUpsideDown, LandscapeLeft, LandscapeRight];

    // What xtool puts in the Info.plist it generates (Planner.swift) when the project's plist doesn't say.
    public const string XtoolDefaultShortVersion = "1.0.0";
    public const string XtoolDefaultBuildVersion = "1";

    /// <summary>xtool's orientations when the key is absent: portrait on iPhone, all four on iPad.</summary>
    public static IReadOnlyList<string> XtoolDefaultOrientations(bool iPad) => iPad ? AllOrientations : [Portrait];

    /// <summary>Common privacy keys, with names for a settings page.</summary>
    public static IReadOnlyList<UsageDescriptionKey> UsageDescriptions { get; } =
    [
        new("NSCameraUsageDescription", "Camera"),
        new("NSPhotoLibraryUsageDescription", "Photos"),
        new("NSPhotoLibraryAddUsageDescription", "Photos (add only)"),
        new("NSLocationWhenInUseUsageDescription", "Location when in use"),
        new("NSLocationAlwaysAndWhenInUseUsageDescription", "Location always"),
        new("NSMicrophoneUsageDescription", "Microphone"),
        new("NSContactsUsageDescription", "Contacts"),
        new("NSBluetoothAlwaysUsageDescription", "Bluetooth"),
        new("NSLocalNetworkUsageDescription", "Local network"),
        new("NSFaceIDUsageDescription", "Face ID"),
        new("NSMotionUsageDescription", "Motion"),
        new("NSCalendarsFullAccessUsageDescription", "Calendars"),
        new("NSCalendarsWriteOnlyAccessUsageDescription", "Calendars (add only)"),
        new("NSCalendarsUsageDescription", "Calendars (iOS 16 and earlier)"),
        new("NSRemindersFullAccessUsageDescription", "Reminders"),
        new("NSRemindersUsageDescription", "Reminders (iOS 16 and earlier)"),
        new("NSSpeechRecognitionUsageDescription", "Speech recognition"),
        new("NSUserTrackingUsageDescription", "Tracking"),
    ];

    [GeneratedRegex(@"^NS\w*UsageDescription$")]
    private static partial Regex UsageKeyRegex();

    // Up to three integers separated by periods, as CFBundleShortVersionString and CFBundleVersion need.
    [GeneratedRegex(@"^\d+(\.\d+){0,2}$")]
    private static partial Regex BundleVersionRegex();

    public static bool IsValidBundleVersion(string value) => BundleVersionRegex().IsMatch(value);

    public static string? GetDisplayName(Plist plist) => plist.Root.GetString(DisplayName);
    /// <summary>Null or empty removes the key (xtool then shows the product name).</summary>
    public static void SetDisplayName(Plist plist, string? value) => SetOrRemove(plist, DisplayName, value);

    public static string? GetShortVersion(Plist plist) => plist.Root.GetString(ShortVersion);
    public static void SetShortVersion(Plist plist, string? value) => SetOrRemove(plist, ShortVersion, value);

    public static string? GetBuildVersion(Plist plist) => plist.Root.GetString(BuildVersion);
    public static void SetBuildVersion(Plist plist, string? value) => SetOrRemove(plist, BuildVersion, value);

    /// <summary>The iPhone (or iPad) orientations, or null when the key is absent (xtool's default applies).</summary>
    public static IReadOnlyList<string>? GetOrientations(Plist plist, bool iPad = false) =>
        plist.Root.GetStringArray(iPad ? OrientationsIpad : Orientations);

    /// <summary>Sets the iPhone (or iPad) orientations; null removes the key.</summary>
    public static void SetOrientations(Plist plist, bool iPad, IEnumerable<string>? orientations)
    {
        var key = iPad ? OrientationsIpad : Orientations;
        if (orientations == null) plist.Root.Remove(key);
        else plist.Root.SetStringArray(key, orientations);
    }

    /// <summary>UILaunchScreen, or null when absent (xtool adds an empty one to apps).</summary>
    public static PlistDict? GetLaunchScreen(Plist plist) => plist.Root.GetDict(LaunchScreen);

    public static PlistDict GetOrAddLaunchScreen(Plist plist) => plist.Root.GetOrAddDict(LaunchScreen);

    public static IReadOnlyList<UrlType> GetUrlTypes(Plist plist) =>
        plist.Root.GetArray(UrlTypes)?.Dicts
            .Select(d => new UrlType(d.GetString(UrlName), d.GetStringArray(UrlSchemes) ?? [], d.GetString(UrlRole)))
            .ToList() ?? [];

    /// <summary>Every URL scheme of every URL type.</summary>
    public static IReadOnlyList<string> GetUrlSchemes(Plist plist) => GetUrlTypes(plist).SelectMany(t => t.Schemes).ToList();

    /// <summary>
    /// Writes the URL types. Existing entries are updated in place (by position), so keys this model
    /// doesn't know (an icon, for example) stay; extra entries are removed; none removes the key.
    /// </summary>
    public static void SetUrlTypes(Plist plist, IEnumerable<UrlType> types)
    {
        var list = types.ToList();
        if (list.Count == 0)
        {
            plist.Root.Remove(UrlTypes);
            return;
        }
        var array = plist.Root.GetOrAddArray(UrlTypes);
        var dicts = array.Dicts;
        for (var i = 0; i < list.Count; i++)
        {
            var dict = i < dicts.Count ? dicts[i] : array.AddDict();
            var type = list[i];
            SetOrRemove(dict, UrlName, type.Name);
            dict.SetStringArray(UrlSchemes, type.Schemes);
            SetOrRemove(dict, UrlRole, type.Role);
        }
        for (var i = dicts.Count - 1; i >= list.Count; i--) array.Remove(dicts[i]);
    }

    public static string? GetUsageDescription(Plist plist, string key) => plist.Root.GetString(key);

    /// <summary>Null or empty removes the key.</summary>
    public static void SetUsageDescription(Plist plist, string key, string? text) => SetOrRemove(plist, key, text);

    /// <summary>
    /// The usage descriptions in the plist, in file order: known keys with their names, other
    /// NS...UsageDescription keys named by their key.
    /// </summary>
    public static IReadOnlyList<(UsageDescriptionKey Key, string Text)> FindUsageDescriptions(Plist plist)
    {
        var result = new List<(UsageDescriptionKey, string)>();
        foreach (var key in plist.Root.Keys.Distinct())
        {
            var known = UsageDescriptions.FirstOrDefault(u => u.Key == key);
            if (known == null && !UsageKeyRegex().IsMatch(key)) continue;
            if (plist.Root.GetString(key) is { } text) result.Add((known ?? new UsageDescriptionKey(key, key), text));
        }
        return result;
    }

    private static void SetOrRemove(Plist plist, string key, string? value) => SetOrRemove(plist.Root, key, value);

    private static void SetOrRemove(PlistDict dict, string key, string? value)
    {
        if (string.IsNullOrEmpty(value)) dict.Remove(key);
        else dict.SetString(key, value);
    }
}

/// <summary>Common entitlement keys for the entitlements plist (xtool.yml entitlementsPath).</summary>
public static class EntitlementKeys
{
    public const string AppGroups = "com.apple.security.application-groups";
    public const string KeychainAccessGroups = "keychain-access-groups";
    public const string PushEnvironment = "aps-environment";
    public const string AssociatedDomains = "com.apple.developer.associated-domains";
    public const string WifiInfo = "com.apple.developer.networking.wifi-info";
    public const string HealthKit = "com.apple.developer.healthkit";
    public const string HomeKit = "com.apple.developer.homekit";
    public const string Siri = "com.apple.developer.siri";
    public const string IncreasedMemoryLimit = "com.apple.developer.kernel.increased-memory-limit";
    public const string DataProtection = "com.apple.developer.default-data-protection";

    // Support levels follow xtool's signing (XKit DeveloperServicesCapability.swift and
    // DeveloperServicesAddAppOperation.swift): it registers the capabilities it knows on the App ID, and
    // with a free team it drops the paid ones.
    public static IReadOnlyList<EntitlementKey> Common { get; } =
    [
        new(AppGroups, "App Groups", PlistKind.Array, CapabilitySupport.Any),
        new(KeychainAccessGroups, "Keychain sharing", PlistKind.Array, CapabilitySupport.ReplacedByXtool),
        new(PushEnvironment, "Push notifications", PlistKind.String, CapabilitySupport.PaidOnly),
        new(AssociatedDomains, "Associated domains", PlistKind.Array, CapabilitySupport.PaidOnly),
        new(WifiInfo, "Access Wi-Fi information", PlistKind.Boolean, CapabilitySupport.NotRegistered),
        new(HealthKit, "HealthKit", PlistKind.Boolean, CapabilitySupport.Any),
        new(HomeKit, "HomeKit", PlistKind.Boolean, CapabilitySupport.Any),
        new(Siri, "Siri", PlistKind.Boolean, CapabilitySupport.PaidOnly),
        new(IncreasedMemoryLimit, "Increased memory limit", PlistKind.Boolean, CapabilitySupport.NotRegistered),
        new(DataProtection, "Data protection", PlistKind.String, CapabilitySupport.Any),
    ];
}
