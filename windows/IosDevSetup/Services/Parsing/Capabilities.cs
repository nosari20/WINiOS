namespace IosDevSetup.Services;

/// <summary>What xtool's signing does with an entitlement.</summary>
public enum CapabilitySupport
{
    /// <summary>Registered on the App ID with free and paid accounts.</summary>
    Any,
    /// <summary>Registered with a paid account; with a free one xtool leaves it out of the app.</summary>
    PaidOnly,
    /// <summary>xtool doesn't know it, so the App ID and profile never allow it.</summary>
    NotRegistered,
    /// <summary>xtool overwrites it (keychain-access-groups becomes the app's own group).</summary>
    ReplacedByXtool,
}

/// <summary>A problem with the project's entitlements that signing will run into.</summary>
public sealed record SigningWarning(string Key, string Message);

/// <summary>
/// Capabilities (entitlements) as xtool signs them: what each needs, and the problems to report before a
/// Run or an .ipa export rather than after (paid capabilities silently dropped with a free Apple ID, more
/// than one App Group with a free Apple ID, entitlements xtool can't register or replaces).
/// </summary>
public static class Capabilities
{
    /// <summary>A free team's development profiles last 7 days; a paid team's last a year.</summary>
    private const int FreeProfileMaxDays = 10;

    /// <summary>One line for the Signing tab: what the capability needs.</summary>
    public static string Note(EntitlementKey key) => key.Support switch
    {
        CapabilitySupport.Any when key.Key == EntitlementKeys.AppGroups =>
            "Free or paid account (a free one allows one group). Signing renames each group like the bundle ID: "
            + "group.com.you.shared becomes group.XTL-….com.you.shared, the name to use in code.",
        CapabilitySupport.Any => "Free or paid account.",
        CapabilitySupport.PaidOnly => "Paid developer account only: with a free Apple ID, signing leaves it out.",
        CapabilitySupport.NotRegistered => "xtool can't set this one up with Apple, so signing won't allow it.",
        CapabilitySupport.ReplacedByXtool => "xtool always sets this to the app's own group: the keychain can't be shared with other apps.",
        _ => "",
    };

    /// <summary>
    /// The problems signing will meet. <paramref name="freeTeam"/>: whether the signing team is a free one;
    /// null when not known yet (then only the problems of every account are reported).
    /// </summary>
    public static IReadOnlyList<SigningWarning> Check(Plist? entitlements, bool? freeTeam)
    {
        var warnings = new List<SigningWarning>();
        if (entitlements == null) return warnings;
        var root = entitlements.Root;
        foreach (var key in EntitlementKeys.Common)
        {
            if (!IsSet(root, key)) continue;
            var message = key.Support switch
            {
                CapabilitySupport.PaidOnly when freeTeam == true =>
                    $"{key.Name} needs a paid Apple Developer account: signing with a free Apple ID leaves it out, so the app runs without it.",
                CapabilitySupport.NotRegistered =>
                    $"xtool can't register {key.Name} with Apple, so the signing profile won't allow it: "
                    + "with a free Apple ID it is left out, with a paid one the device may refuse the install.",
                CapabilitySupport.ReplacedByXtool =>
                    "xtool replaces keychain-access-groups with the app's own group: the groups set here are ignored.",
                CapabilitySupport.Any when key.Key == EntitlementKeys.AppGroups && freeTeam == true
                    && root.GetStringArray(key.Key) is { Count: > 1 } =>
                    "A free Apple ID allows one App Group per app: signing will stop. Keep one group.",
                _ => null,
            };
            if (message != null) warnings.Add(new SigningWarning(key.Key, message));
        }
        return warnings;
    }

    private static bool IsSet(PlistDict root, EntitlementKey key) => key.Kind switch
    {
        PlistKind.Boolean => root.GetBool(key.Key) == true,
        PlistKind.Array => root.GetStringArray(key.Key) is { Count: > 0 },
        _ => !string.IsNullOrWhiteSpace(root.GetString(key.Key)),
    };

    /// <summary>The 1-based line of a key in a plist's text (1 when it isn't there), for the Issues panel.</summary>
    public static int LineOf(string plistText, string key)
    {
        var lines = plistText.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Contains($"<key>{key}</key>", StringComparison.Ordinal)) return i + 1;
        return 1;
    }

    /// <summary>Whether a team is a free one, from the lifetime of its newest profile on the device; null when unknown.</summary>
    public static bool? IsFreeTeam(IEnumerable<DeviceProfile> profiles, string teamId) =>
        profiles.Where(p => p.IsFree != null && string.Equals(p.TeamId, teamId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.ExpiresUtc.AddDays(-p.Days!.Value))
            .Select(p => p.IsFree)
            .FirstOrDefault();

    internal static bool IsFreeLifetime(int days) => days <= FreeProfileMaxDays;
}

/// <summary>
/// A provisioning profile on the device: the app ID it signs ("TEAM.XTL-ID.com.you.app"), when it expires
/// (UTC) and how many days it lasts (null from an older device helper).
/// </summary>
public sealed record DeviceProfile(string AppId, DateTime ExpiresUtc, int? Days)
{
    public string TeamId => AppId.Split('.')[0];

    /// <summary>A free team's profile (7 days); null when the lifetime isn't known.</summary>
    public bool? IsFree => Days is { } d ? Capabilities.IsFreeLifetime(d) : null;

    /// <summary>Parses a line of device-tools.sh profiles: app ID, expiry, and days, tab-separated.</summary>
    public static DeviceProfile? Parse(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length < 2 || parts[0].Length == 0) return null;
        if (!DateTime.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var expires))
            return null;
        int? days = parts.Length > 2 && int.TryParse(parts[2], out var d) && d > 0 ? d : null;
        return new DeviceProfile(parts[0], expires, days);
    }
}
