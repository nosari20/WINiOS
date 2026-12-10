using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class CapabilitiesTests
{
    private static Plist Entitlements(string body) => Plist.Parse($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        {body}
        </dict>
        </plist>
        """);

    private const string Push = "<key>aps-environment</key>\n<string>development</string>";
    private const string HealthKit = "<key>com.apple.developer.healthkit</key>\n<true/>";
    private const string WifiInfo = "<key>com.apple.developer.networking.wifi-info</key>\n<true/>";
    private const string TwoGroups = "<key>com.apple.security.application-groups</key>\n<array>\n<string>group.com.acme.a</string>\n<string>group.com.acme.b</string>\n</array>";
    private const string OneGroup = "<key>com.apple.security.application-groups</key>\n<array>\n<string>group.com.acme.a</string>\n</array>";
    private const string Keychain = "<key>keychain-access-groups</key>\n<array>\n<string>$(AppIdentifierPrefix)com.acme.shared</string>\n</array>";

    [Fact]
    public void Each_common_entitlement_says_what_a_free_account_gets()
    {
        Assert.All(EntitlementKeys.Common, k => Assert.False(string.IsNullOrWhiteSpace(Capabilities.Note(k))));
        Assert.Equal(CapabilitySupport.PaidOnly, Support(EntitlementKeys.PushEnvironment));
        Assert.Equal(CapabilitySupport.PaidOnly, Support(EntitlementKeys.AssociatedDomains));
        Assert.Equal(CapabilitySupport.PaidOnly, Support(EntitlementKeys.Siri));
        Assert.Equal(CapabilitySupport.Any, Support(EntitlementKeys.AppGroups));
        Assert.Equal(CapabilitySupport.Any, Support(EntitlementKeys.HealthKit));
        Assert.Equal(CapabilitySupport.NotRegistered, Support(EntitlementKeys.WifiInfo));
        Assert.Equal(CapabilitySupport.ReplacedByXtool, Support(EntitlementKeys.KeychainAccessGroups));
    }

    private static CapabilitySupport Support(string key) => EntitlementKeys.Common.Single(k => k.Key == key).Support;

    [Fact]
    public void Paid_only_capability_warns_with_a_free_team()
    {
        var w = Assert.Single(Capabilities.Check(Entitlements(Push), freeTeam: true));
        Assert.Equal(EntitlementKeys.PushEnvironment, w.Key);
        Assert.Contains("paid", w.Message);
    }

    [Fact]
    public void Paid_only_capability_is_fine_with_a_paid_or_unknown_team()
    {
        Assert.Empty(Capabilities.Check(Entitlements(Push), freeTeam: false));
        Assert.Empty(Capabilities.Check(Entitlements(Push), freeTeam: null));
    }

    [Fact]
    public void Free_capability_never_warns()
    {
        Assert.Empty(Capabilities.Check(Entitlements(HealthKit + OneGroup), freeTeam: true));
    }

    [Fact]
    public void Capability_xtool_cannot_register_always_warns()
    {
        Assert.Single(Capabilities.Check(Entitlements(WifiInfo), freeTeam: false));
        Assert.Single(Capabilities.Check(Entitlements(WifiInfo), freeTeam: null));
    }

    [Fact]
    public void Keychain_groups_warn_that_xtool_replaces_them()
    {
        var w = Assert.Single(Capabilities.Check(Entitlements(Keychain), freeTeam: false));
        Assert.Equal(EntitlementKeys.KeychainAccessGroups, w.Key);
    }

    [Fact]
    public void Free_team_allows_one_app_group()
    {
        var w = Assert.Single(Capabilities.Check(Entitlements(TwoGroups), freeTeam: true));
        Assert.Equal(EntitlementKeys.AppGroups, w.Key);
        Assert.Empty(Capabilities.Check(Entitlements(TwoGroups), freeTeam: false));
    }

    [Fact]
    public void Unset_or_off_entitlements_do_not_warn()
    {
        Assert.Empty(Capabilities.Check(Entitlements("<key>com.apple.developer.siri</key>\n<false/>"), freeTeam: true));
        Assert.Empty(Capabilities.Check(Entitlements("<key>aps-environment</key>\n<string></string>"), freeTeam: true));
        Assert.Empty(Capabilities.Check(null, freeTeam: true));
    }

    [Fact]
    public void Warnings_point_at_the_key_line()
    {
        var plist = Entitlements(HealthKit + "\n" + Push);
        var text = plist.ToXml();
        var line = Capabilities.LineOf(text, EntitlementKeys.PushEnvironment);
        Assert.Contains("<key>aps-environment</key>", text.Split('\n')[line - 1]);
        Assert.Equal(1, Capabilities.LineOf(text, "missing.key"));
    }

    // BuildService writes each warning in the compiler's format, so it lands in Issues at its key.
    [Fact]
    public void Warning_lines_become_issues_at_the_entitlements_file()
    {
        var parser = new IssueParser { BaseDir = @"C:\Projects\Hello", Distro = "Ubuntu" };
        var w = Capabilities.Check(Entitlements(Push), freeTeam: true)[0];
        var issue = parser.Feed($"App.entitlements:7:1: warning: {w.Message}")!;
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(@"C:\Projects\Hello\App.entitlements", issue.File);
        Assert.Equal(7, issue.Line);
        Assert.Equal(w.Message, issue.Message);
    }

    [Fact]
    public void Profile_lines_parse_with_their_lifetime()
    {
        var p = DeviceProfile.Parse("ABCDE12345.XTL-ABCDE12345.com.acme.tally\t2026-12-16T19:59:39\t7")!;
        Assert.Equal("ABCDE12345", p.TeamId);
        Assert.Equal(new DateTime(2026, 12, 16, 19, 59, 39, DateTimeKind.Utc), p.ExpiresUtc);
        Assert.Equal(7, p.Days);
        Assert.True(p.IsFree);

        Assert.False(DeviceProfile.Parse("ABCDE12345.com.acme.tally\t2027-12-16T19:59:39\t365")!.IsFree);
        Assert.Null(DeviceProfile.Parse("ABCDE12345.com.acme.tally\t2027-12-16T19:59:39")!.IsFree);  // older helper
        Assert.Null(DeviceProfile.Parse("garbage"));
    }

    [Fact]
    public void Team_kind_comes_from_its_own_profiles()
    {
        var profiles = new[]
        {
            DeviceProfile.Parse("FREE111111.XTL-1.com.a\t2026-12-16T00:00:00\t7")!,
            DeviceProfile.Parse("PAID222222.com.b\t2027-12-16T00:00:00\t365")!,
        };
        Assert.True(Capabilities.IsFreeTeam(profiles, "FREE111111"));
        Assert.False(Capabilities.IsFreeTeam(profiles, "PAID222222"));
        Assert.Null(Capabilities.IsFreeTeam(profiles, "OTHER33333"));
    }
}
