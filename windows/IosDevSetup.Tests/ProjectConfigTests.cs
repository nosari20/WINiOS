using System.Text.RegularExpressions;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class XtoolConfigTests
{
    // An app with a broadcast extension: a comment, an extension, keys in xtool's order.
    private static readonly string AppWithExtension = Lf("""
        version: 1
        # Change this to an identifier of your own (reverse domain).
        bundleID: com.example.cast
        product: Cast
        infoPath: Config/App-Info.plist
        extensions:
          - product: CastBroadcast
            infoPath: Config/Broadcast-Info.plist
        """);

    internal static string Lf(string text) => text.ReplaceLineEndings("\n") + "\n";

    [Fact]
    public void Reads_scalars_and_extensions()
    {
        var config = XtoolConfig.Parse(AppWithExtension);

        Assert.Equal(1, config.Version);
        Assert.Equal("com.example.cast", config.BundleId);
        Assert.Equal("Cast", config.Product);
        Assert.Equal("Config/App-Info.plist", config.InfoPath);
        Assert.Null(config.IconPath);
        Assert.Equal(["version", "bundleID", "product", "infoPath", "extensions"], config.Keys);
        var ext = Assert.Single(config.Extensions);
        Assert.Equal("CastBroadcast", ext.Product);
        Assert.Equal("Config/Broadcast-Info.plist", ext.InfoPath);
        Assert.Null(ext.BundleId);
        Assert.Equal(7, ext.Line);
        Assert.Equal("com.example.cast.CastBroadcast", ext.EffectiveBundleId(config.BundleId));
        Assert.Empty(config.Problems());
    }

    [Fact]
    public void Unchanged_text_round_trips()
    {
        Assert.Equal(AppWithExtension, XtoolConfig.Parse(AppWithExtension).ToText());
        const string noFinalNewline = "version: 1\nbundleID: com.example.a";
        Assert.Equal(noFinalNewline, XtoolConfig.Parse(noFinalNewline).ToText());
    }

    [Fact]
    public void Setting_a_key_changes_only_its_line()
    {
        var config = XtoolConfig.Parse(AppWithExtension);
        config.BundleId = "com.example.other";

        var expected = AppWithExtension.Replace("bundleID: com.example.cast", "bundleID: com.example.other");
        Assert.Equal(expected, config.ToText());
        var reloaded = XtoolConfig.Parse(config.ToText());
        Assert.Equal("com.example.other", reloaded.BundleId);
        Assert.Equal("CastBroadcast", Assert.Single(reloaded.Extensions).Product);
    }

    [Fact]
    public void New_keys_go_in_xtool_order()
    {
        var config = XtoolConfig.Parse(AppWithExtension);
        config.IconPath = "Resources/AppIcon.png";
        config.EntitlementsPath = "Config/App.entitlements";
        config.OrgId = "com.example";

        Assert.Equal(Lf("""
            version: 1
            orgID: com.example
            # Change this to an identifier of your own (reverse domain).
            bundleID: com.example.cast
            product: Cast
            infoPath: Config/App-Info.plist
            entitlementsPath: Config/App.entitlements
            iconPath: Resources/AppIcon.png
            extensions:
              - product: CastBroadcast
                infoPath: Config/Broadcast-Info.plist
            """), config.ToText());
        var reloaded = XtoolConfig.Parse(config.ToText());
        Assert.Equal("Resources/AppIcon.png", reloaded.IconPath);
        Assert.Equal("Config/App.entitlements", reloaded.EntitlementsPath);
    }

    [Fact]
    public void First_key_goes_above_the_comment_of_the_first_line_but_below_a_header()
    {
        var config = XtoolConfig.Parse(Lf("""
            # My app

            # The identifier
            bundleID: com.example.a
            """));
        config.Version = 1;
        Assert.Equal(Lf("""
            # My app

            version: 1
            # The identifier
            bundleID: com.example.a
            """), config.ToText());
    }

    [Fact]
    public void Unknown_keys_and_their_blocks_are_kept()
    {
        var text = Lf("""
            version: 1
            bundleID: com.example.a # the app
            futureKey:
              nested: [1, 2]
              other: "x"

            # trailing comment
            anotherKey: yes
            """);
        var config = XtoolConfig.Parse(text);
        config.BundleId = "com.example.b";
        config.Product = "App";
        config.SkipLsp = true;

        Assert.Equal(Lf("""
            version: 1
            bundleID: com.example.b # the app
            product: App
            skipLSP: true
            futureKey:
              nested: [1, 2]
              other: "x"

            # trailing comment
            anotherKey: yes
            """), config.ToText());
        Assert.Equal("yes", config.Get("anotherKey"));
        Assert.Null(config.Get("futureKey"));
        Assert.True(config.ContainsKey("futureKey"));
        Assert.True(XtoolConfig.Parse(config.ToText()).SkipLsp);
    }

    [Fact]
    public void Removing_a_key_removes_its_block()
    {
        var config = XtoolConfig.Parse(AppWithExtension);
        Assert.True(config.Remove("extensions"));
        Assert.True(config.Remove("product"));
        Assert.False(config.Remove("iconPath"));
        Assert.Equal(Lf("""
            version: 1
            # Change this to an identifier of your own (reverse domain).
            bundleID: com.example.cast
            infoPath: Config/App-Info.plist
            """), config.ToText());

        config.InfoPath = null;
        Assert.False(config.ContainsKey("infoPath"));
    }

    [Theory]
    [InlineData("bundleID: \"com.example.a\"", "com.example.a")]
    [InlineData("bundleID: 'it''s'", "it's")]
    [InlineData("bundleID: \"a\\tb \\\"q\\\" \\u00e9\"", "a\tb \"q\" \u00e9")]
    [InlineData("bundleID: com.example.a # note", "com.example.a")]
    [InlineData("bundleID: com.example#x", "com.example#x")]
    [InlineData("bundleID: \"a # not a comment\" # comment", "a # not a comment")]
    [InlineData("bundleID: ~", null)]
    [InlineData("bundleID:", null)]
    [InlineData("\"bundleID\": com.example.a", "com.example.a")]
    [InlineData("bundleID: !!str com.example.a", "com.example.a")]
    public void Reads_scalar_styles(string line, string? expected)
    {
        Assert.Equal(expected, XtoolConfig.Parse("version: 1\n" + line + "\n").BundleId);
    }

    [Theory]
    [InlineData("com.example.a", "com.example.a")]
    [InlineData("Config/Info.plist", "Config/Info.plist")]
    [InlineData("a: b", "\"a: b\"")]
    [InlineData("a #b", "\"a #b\"")]
    [InlineData("@app", "\"@app\"")]
    [InlineData("true", "\"true\"")]
    [InlineData("no", "\"no\"")]
    [InlineData("1.0", "\"1.0\"")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("12", "\"12\"")]
    [InlineData(" padded", "\" padded\"")]
    [InlineData("say \"hi\"\n", "\"say \\\"hi\\\"\\n\"")]
    [InlineData("", "\"\"")]
    public void Quotes_values_only_when_needed(string value, string written)
    {
        var config = XtoolConfig.Parse("version: 1\n");
        config.Product = value;
        Assert.Equal("version: 1\nproduct: " + written + "\n", config.ToText());
        Assert.Equal(value, XtoolConfig.Parse(config.ToText()).Product);
    }

    [Fact]
    public void Keeps_the_quote_style_and_comment_of_a_value()
    {
        var config = XtoolConfig.Parse("version: 1\nbundleID: 'com.example.a'  # mine\nproduct: \"A\"\ninfoPath:   # later\n");
        config.BundleId = "com.example.b";
        config.Product = "B";
        config.InfoPath = "Info.plist";
        Assert.Equal("version: 1\nbundleID: 'com.example.b'  # mine\nproduct: \"B\"\ninfoPath: Info.plist # later\n", config.ToText());
    }

    [Fact]
    public void Version_and_skipLSP_are_written_unquoted()
    {
        var config = XtoolConfig.Parse("bundleID: com.example.a\n");
        config.Set("version", "1");
        config.Set("skipLSP", "false");
        Assert.Equal("version: 1\nbundleID: com.example.a\nskipLSP: false\n", config.ToText());
        Assert.Equal(1, config.Version);
        Assert.False(config.SkipLsp);
    }

    [Fact]
    public void Keeps_crlf_line_endings()
    {
        var text = AppWithExtension.ReplaceLineEndings("\r\n");
        var config = XtoolConfig.Parse(text);
        Assert.Equal("com.example.cast", config.BundleId);
        config.IconPath = "Icon.png";
        Assert.Equal(text.Replace("infoPath: Config/App-Info.plist\r\n", "infoPath: Config/App-Info.plist\r\niconPath: Icon.png\r\n"), config.ToText());
    }

    [Fact]
    public void Reads_xtool_style_extensions_with_their_own_keys()
    {
        var config = XtoolConfig.Parse(Lf("""
            version: 1
            bundleID: com.example.demo
            product: Demo
            extensions:
            - product: DemoWidget
              infoPath: Support/DemoWidget-Info.plist
              bundleID: com.example.demo.widget
              entitlementsPath: Support/Widget.entitlements
              resources:
              - Support/widget.json
              - "Support/with space.txt"
              customKey: kept

            - product: DemoIntents
              infoPath: Support/DemoIntents-Info.plist
              resources: [a.txt, 'b.txt']
            - {product: DemoShare, infoPath: Support/Share-Info.plist}
            skipLSP: true
            """));

        Assert.Equal(3, config.Extensions.Count);
        var widget = config.Extensions[0];
        Assert.Equal("DemoWidget", widget.Product);
        Assert.Equal("com.example.demo.widget", widget.EffectiveBundleId(config.BundleId));
        Assert.Equal("Support/Widget.entitlements", widget.EntitlementsPath);
        Assert.Equal(["Support/widget.json", "Support/with space.txt"], widget.Resources);
        Assert.Equal("kept", widget.Get("customKey"));
        Assert.Equal(["a.txt", "b.txt"], config.Extensions[1].Resources);
        Assert.Equal("com.example.demo.DemoIntents", config.Extensions[1].EffectiveBundleId(config.BundleId));
        Assert.Equal(14, config.Extensions[1].Line);
        Assert.Equal("Support/Share-Info.plist", config.Extensions[2].InfoPath);
        Assert.True(config.SkipLsp);
    }

    [Fact]
    public void Reads_and_writes_resources()
    {
        var config = XtoolConfig.Parse(Lf("""
            version: 1
            bundleID: com.example.a
            resources:
            - Resources/top.txt
            # a comment inside
            - Resources/more
            """));
        Assert.Equal(["Resources/top.txt", "Resources/more"], config.Resources);

        config.SetList("resources", ["Resources/one.txt", "two: three"]);
        Assert.Equal(Lf("""
            version: 1
            bundleID: com.example.a
            resources:
            - Resources/one.txt
            - "two: three"
            """), config.ToText());
        Assert.Equal(["Resources/one.txt", "two: three"], XtoolConfig.Parse(config.ToText()).Resources);

        config.SetList("resources", []);
        Assert.Equal("version: 1\nbundleID: com.example.a\nresources: []\n", config.ToText());
        Assert.Empty(config.Resources);
        config.SetList("resources", null);
        Assert.Equal("version: 1\nbundleID: com.example.a\n", config.ToText());
    }

    [Fact]
    public void A_new_list_follows_the_indentation_of_other_lists()
    {
        var config = XtoolConfig.Parse(AppWithExtension);
        config.SetList("resources", ["Resources/a.txt"]);
        Assert.Contains("infoPath: Config/App-Info.plist\nresources:\n  - Resources/a.txt\nextensions:\n", config.ToText());
        Assert.Equal(["Resources/a.txt"], config.Resources);
        Assert.Single(config.Extensions);
    }

    [Fact]
    public void Setting_a_scalar_over_a_block_replaces_the_block()
    {
        var config = XtoolConfig.Parse("version: 1\nbundleID: com.example.a\nresources:\n  - a\n  - b\nproduct: A\n");
        config.Set("resources", "single");
        Assert.Equal("version: 1\nbundleID: com.example.a\nresources: single\nproduct: A\n", config.ToText());
    }

    [Fact]
    public void Create_makes_a_minimal_file()
    {
        Assert.Equal("version: 1\nbundleID: com.example.new\n", XtoolConfig.Create("com.example.new").ToText());
        var empty = XtoolConfig.Parse("");
        empty.BundleId = "com.example.a";
        Assert.Equal("bundleID: com.example.a\n", empty.ToText());
    }

    [Fact]
    public void Reports_what_xtool_would_reject()
    {
        var config = XtoolConfig.Parse(Lf("""
            version: 2
            iconPath: Icon.jpg
            extensions:
              - product: Widget
              - infoPath: Other-Info.plist
            """));
        Assert.Equal(
        [
            "version 2 isn't supported: xtool reads version 1.",
            "Set bundleID (or orgID).",
            "iconPath must be a .png file.",
            "Extension Widget (line 4) has no infoPath.",
            "Extension #2 (line 5) has no product.",
        ], config.Problems());

        Assert.Contains("version is missing (xtool needs \"version: 1\").", XtoolConfig.Parse("orgID: com.example\n").Problems());
    }

    [Fact]
    public void Effective_bundle_id_uses_orgID_and_the_product()
    {
        var config = XtoolConfig.Parse("version: 1\norgID: com.example\n");
        Assert.Equal("com.example.Demo", config.EffectiveBundleId("Demo"));
        Assert.Empty(config.Problems());
    }
}

public class PlistTests
{
    // Formatted as Xcode writes it, with a comment and values of every type.
    private static readonly string InfoPlist = Tabs("""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <!-- The name under the icon. -->
            <key>CFBundleDisplayName</key>
            <string>Cast</string>
            <key>ITSAppUsesNonExemptEncryption</key>
            <false/>
            <key>LSRequiresIPhoneOS</key>
            <true/>
            <key>NSExtension</key>
            <dict>
                <key>NSExtensionPointIdentifier</key>
                <string>com.apple.broadcast-services-upload</string>
                <key>RPBroadcastProcessMode</key>
                <string>RPBroadcastProcessModeSampleBuffer</string>
            </dict>
            <key>UIApplicationSceneManifest</key>
            <dict/>
            <key>UIRequiredDeviceCapabilities</key>
            <array>
                <string>arm64</string>
            </array>
            <key>XCustomData</key>
            <data>
            AAECAw==
            </data>
            <key>XCustomDate</key>
            <date>2024-01-02T03:04:05Z</date>
            <key>XCustomInteger</key>
            <integer>42</integer>
            <key>XCustomReal</key>
            <real>1.5</real>
            <key>XEmpty</key>
            <string></string>
            <key>XSpace</key>
            <string> </string>
        </dict>
        </plist>
        """);

    [Fact]
    public void Unchanged_plist_round_trips_exactly()
    {
        Assert.Equal(InfoPlist, Plist.Parse(InfoPlist).ToXml());
        var crlf = InfoPlist.ReplaceLineEndings("\r\n");
        Assert.Equal(crlf, Plist.Parse(crlf).ToXml());
    }

    [Fact]
    public void Reads_values_by_type()
    {
        var root = Plist.Parse(InfoPlist).Root;
        Assert.Equal("Cast", root.GetString("CFBundleDisplayName"));
        Assert.False(root.GetBool("ITSAppUsesNonExemptEncryption"));
        Assert.True(root.GetBool("LSRequiresIPhoneOS"));
        Assert.Equal(42, root.GetInteger("XCustomInteger"));
        Assert.Equal(["arm64"], root.GetStringArray("UIRequiredDeviceCapabilities"));
        Assert.Equal("RPBroadcastProcessModeSampleBuffer", root.GetDict("NSExtension")!.GetString("RPBroadcastProcessMode"));
        Assert.Equal(PlistKind.Data, root.KindOf("XCustomData"));
        Assert.Equal(PlistKind.Real, root.KindOf("XCustomReal"));
        Assert.Equal("", root.GetString("XEmpty"));
        Assert.Equal(" ", root.GetString("XSpace"));
        Assert.Null(root.KindOf("Missing"));
        Assert.Null(root.GetString("LSRequiresIPhoneOS")); // wrong type
        Assert.Equal(12, root.Count);
    }

    [Fact]
    public void Edits_in_place_and_inserts_in_sorted_order()
    {
        var plist = Plist.Parse(InfoPlist);
        plist.Root.SetString("CFBundleDisplayName", "Cast & <Co>");
        plist.Root.SetString("CFBundleShortVersionString", "2.0");     // sorts after CFBundleDisplayName
        plist.Root.SetBool("LSRequiresIPhoneOS", false);
        plist.Root.SetInteger("XCustomInteger", -7);
        plist.Root.SetString("AAFirst", "a");                          // goes above the comment of the first key
        plist.Root.Remove("UIApplicationSceneManifest");
        plist.Root.GetDict("NSExtension")!.SetString("NSExtensionPrincipalClass", "SampleHandler");

        var xml = plist.ToXml();
        Assert.Contains(Tabs("""
            <dict>
                <key>AAFirst</key>
                <string>a</string>
                <!-- The name under the icon. -->
                <key>CFBundleDisplayName</key>
                <string>Cast &amp; &lt;Co&gt;</string>
                <key>CFBundleShortVersionString</key>
                <string>2.0</string>
                <key>ITSAppUsesNonExemptEncryption</key>
            """), xml);
        Assert.Contains("\t\t<key>NSExtensionPrincipalClass</key>\n\t\t<string>SampleHandler</string>\n\t\t<key>RPBroadcastProcessMode</key>", xml);
        Assert.DoesNotContain("UIApplicationSceneManifest", xml);

        var reloaded = Plist.Parse(xml).Root;
        Assert.Equal("Cast & <Co>", reloaded.GetString("CFBundleDisplayName"));
        Assert.False(reloaded.GetBool("LSRequiresIPhoneOS"));
        Assert.Equal(-7, reloaded.GetInteger("XCustomInteger"));
        Assert.Equal(PlistKind.Date, reloaded.KindOf("XCustomDate"));
        Assert.Contains("\t<data>\n\tAAECAw==\n\t</data>", xml);
        Assert.Equal(xml, Plist.Parse(xml).ToXml());
    }

    [Fact]
    public void Unsorted_keys_get_new_keys_at_the_end()
    {
        var plist = Plist.Parse(Wrap("<key>B</key><string>b</string><key>A</key><string>a</string>"));
        plist.Root.SetString("C0", "c");
        plist.Root.SetString("AA", "x");
        Assert.Equal(["B", "A", "C0", "AA"], plist.Root.Keys);
    }

    [Fact]
    public void Create_writes_an_empty_apple_plist()
    {
        var plist = Plist.Create();
        Assert.Equal(Tabs("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict/>
            </plist>
            """), plist.ToXml());

        plist.Root.SetStringArray("com.apple.security.application-groups", ["group.com.example.a"]);
        plist.Root.SetDict("UILaunchScreen");
        plist.Root.SetArray("Empty");
        Assert.Equal(Tabs("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>Empty</key>
                <array/>
                <key>UILaunchScreen</key>
                <dict/>
                <key>com.apple.security.application-groups</key>
                <array>
                    <string>group.com.example.a</string>
                </array>
            </dict>
            </plist>
            """), plist.ToXml());
    }

    [Fact]
    public void Arrays_of_dicts_can_be_edited()
    {
        var plist = Plist.Create();
        var array = plist.Root.GetOrAddArray("Items");
        array.AddDict().SetString("Name", "one");
        array.AddString("two");
        Assert.Equal(2, array.Count);
        Assert.Equal(PlistKind.Dictionary, array.KindAt(0));
        Assert.Equal("two", array.GetString(1));
        Assert.Equal(["two"], array.Strings);
        array.RemoveAt(0);
        Assert.Empty(array.Dicts);
        Assert.Equal(["two"], plist.Root.GetArray("Items")!.Strings);
    }

    [Theory]
    [InlineData("bplist00...")]
    [InlineData("not xml")]
    [InlineData("<root/>")]
    [InlineData("<plist version=\"1.0\"><array/></plist>")]
    public void Rejects_what_isnt_an_xml_dictionary_plist(string text)
    {
        Assert.Throws<FormatException>(() => Plist.Parse(text));
    }

    [Fact]
    public void Missing_doctype_is_added()
    {
        var xml = Plist.Parse("<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>A</key><true/></dict></plist>").ToXml();
        Assert.Contains("<!DOCTYPE plist PUBLIC", xml);
        Assert.Contains("<dict>\n\t<key>A</key>\n\t<true/>\n</dict>", xml);
    }

    // Plist fixtures are indented with spaces in this file; Apple's files use a tab per level.
    internal static string Tabs(string text) =>
        Regex.Replace(XtoolConfigTests.Lf(text), "^(?:    )+", m => new string('\t', m.Length / 4), RegexOptions.Multiline);

    internal static string Wrap(string dictContent) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<plist version=\"1.0\">\n<dict>" + dictContent + "</dict>\n</plist>\n";
}

public class InfoPlistKeysTests
{
    [Fact]
    public void General_keys()
    {
        var plist = Plist.Create();
        Assert.Null(InfoPlistKeys.GetDisplayName(plist));
        InfoPlistKeys.SetDisplayName(plist, "Cast");
        InfoPlistKeys.SetShortVersion(plist, "1.2.3");
        InfoPlistKeys.SetBuildVersion(plist, "45");

        var reloaded = Plist.Parse(plist.ToXml());
        Assert.Equal("Cast", InfoPlistKeys.GetDisplayName(reloaded));
        Assert.Equal("1.2.3", InfoPlistKeys.GetShortVersion(reloaded));
        Assert.Equal("45", InfoPlistKeys.GetBuildVersion(reloaded));

        InfoPlistKeys.SetDisplayName(reloaded, "");
        Assert.False(reloaded.Root.ContainsKey(InfoPlistKeys.DisplayName));
        Assert.True(InfoPlistKeys.IsValidBundleVersion("1.2.3"));
        Assert.False(InfoPlistKeys.IsValidBundleVersion("1.2.3.4"));
        Assert.False(InfoPlistKeys.IsValidBundleVersion("1.0b"));
    }

    [Fact]
    public void Orientations()
    {
        var plist = Plist.Create();
        Assert.Null(InfoPlistKeys.GetOrientations(plist));
        Assert.Equal([InfoPlistKeys.Portrait], InfoPlistKeys.XtoolDefaultOrientations(iPad: false));
        Assert.Equal(4, InfoPlistKeys.XtoolDefaultOrientations(iPad: true).Count);

        InfoPlistKeys.SetOrientations(plist, iPad: false, [InfoPlistKeys.Portrait, InfoPlistKeys.LandscapeLeft]);
        InfoPlistKeys.SetOrientations(plist, iPad: true, InfoPlistKeys.AllOrientations);
        var reloaded = Plist.Parse(plist.ToXml());
        Assert.Equal([InfoPlistKeys.Portrait, InfoPlistKeys.LandscapeLeft], InfoPlistKeys.GetOrientations(reloaded));
        Assert.Equal(InfoPlistKeys.AllOrientations, InfoPlistKeys.GetOrientations(reloaded, iPad: true));
        Assert.Equal(["UISupportedInterfaceOrientations", "UISupportedInterfaceOrientations~ipad"], reloaded.Root.Keys);

        InfoPlistKeys.SetOrientations(reloaded, iPad: true, null);
        Assert.Null(InfoPlistKeys.GetOrientations(reloaded, iPad: true));
    }

    [Fact]
    public void Launch_screen()
    {
        var plist = Plist.Create();
        Assert.Null(InfoPlistKeys.GetLaunchScreen(plist));
        InfoPlistKeys.GetOrAddLaunchScreen(plist).SetString(InfoPlistKeys.LaunchColorName, "LaunchBackground");
        InfoPlistKeys.GetOrAddLaunchScreen(plist).SetBool(InfoPlistKeys.LaunchImageRespectsSafeArea, true);
        var screen = InfoPlistKeys.GetLaunchScreen(Plist.Parse(plist.ToXml()))!;
        Assert.Equal("LaunchBackground", screen.GetString(InfoPlistKeys.LaunchColorName));
        Assert.True(screen.GetBool(InfoPlistKeys.LaunchImageRespectsSafeArea));
    }

    [Fact]
    public void Url_types_are_updated_in_place()
    {
        var plist = Plist.Parse(PlistTests.Wrap("""
            <key>CFBundleURLTypes</key>
            <array>
                <dict>
                    <key>CFBundleTypeRole</key><string>Editor</string>
                    <key>CFBundleURLIconFile</key><string>UrlIcon</string>
                    <key>CFBundleURLName</key><string>com.example.cast</string>
                    <key>CFBundleURLSchemes</key><array><string>cast</string></array>
                </dict>
                <dict>
                    <key>CFBundleURLSchemes</key><array><string>old</string></array>
                </dict>
            </array>
            """));
        var types = InfoPlistKeys.GetUrlTypes(plist);
        Assert.Equal(2, types.Count);
        Assert.Equal("com.example.cast", types[0].Name);
        Assert.Equal("Editor", types[0].Role);
        Assert.Equal(["cast", "old"], InfoPlistKeys.GetUrlSchemes(plist));

        InfoPlistKeys.SetUrlTypes(plist, [types[0] with { Schemes = ["cast", "cast-dev"] }]);
        var reloaded = Plist.Parse(plist.ToXml());
        var only = Assert.Single(InfoPlistKeys.GetUrlTypes(reloaded));
        Assert.Equal(["cast", "cast-dev"], only.Schemes);
        Assert.Equal("Editor", only.Role);
        Assert.Equal("UrlIcon", reloaded.Root.GetArray("CFBundleURLTypes")!.GetDict(0)!.GetString("CFBundleURLIconFile"));

        InfoPlistKeys.SetUrlTypes(reloaded, [only, new UrlType(null, ["second"])]);
        Assert.Equal(["cast", "cast-dev", "second"], InfoPlistKeys.GetUrlSchemes(reloaded));
        InfoPlistKeys.SetUrlTypes(reloaded, []);
        Assert.False(reloaded.Root.ContainsKey(InfoPlistKeys.UrlTypes));
    }

    [Fact]
    public void Usage_descriptions()
    {
        string[] expected =
        [
            "NSCameraUsageDescription", "NSPhotoLibraryUsageDescription", "NSPhotoLibraryAddUsageDescription",
            "NSLocationWhenInUseUsageDescription", "NSMicrophoneUsageDescription", "NSContactsUsageDescription",
            "NSBluetoothAlwaysUsageDescription", "NSLocalNetworkUsageDescription", "NSFaceIDUsageDescription",
            "NSMotionUsageDescription", "NSCalendarsFullAccessUsageDescription", "NSRemindersFullAccessUsageDescription",
            "NSSpeechRecognitionUsageDescription", "NSUserTrackingUsageDescription",
        ];
        foreach (var key in expected) Assert.Contains(InfoPlistKeys.UsageDescriptions, u => u.Key == key);
        Assert.Equal(InfoPlistKeys.UsageDescriptions.Count, InfoPlistKeys.UsageDescriptions.Select(u => u.Key).Distinct().Count());

        var plist = Plist.Parse(PlistTests.Wrap(
            "<key>NSHealthShareUsageDescription</key><string>Steps</string><key>CFBundleDisplayName</key><string>A</string>"));
        InfoPlistKeys.SetUsageDescription(plist, "NSCameraUsageDescription", "Scan codes.");
        var found = InfoPlistKeys.FindUsageDescriptions(Plist.Parse(plist.ToXml()));
        Assert.Equal(2, found.Count);
        // Unsorted keys: the new one went to the end.
        Assert.Equal(("NSHealthShareUsageDescription", "Steps"), (found[0].Key.Name, found[0].Text));
        Assert.Equal(("Camera", "Scan codes."), (found[1].Key.Name, found[1].Text));

        InfoPlistKeys.SetUsageDescription(plist, "NSCameraUsageDescription", null);
        Assert.Null(InfoPlistKeys.GetUsageDescription(plist, "NSCameraUsageDescription"));
    }

    [Fact]
    public void Entitlements_are_plain_plists()
    {
        var plist = Plist.Create();
        plist.Root.SetStringArray(EntitlementKeys.AppGroups, ["group.com.example.cast"]);
        plist.Root.SetStringArray(EntitlementKeys.KeychainAccessGroups, ["ABCDE12345.com.example.cast"]);
        plist.Root.SetBool(EntitlementKeys.WifiInfo, true);
        var reloaded = Plist.Parse(plist.ToXml()).Root;
        Assert.Equal(["group.com.example.cast"], reloaded.GetStringArray(EntitlementKeys.AppGroups));
        Assert.True(reloaded.GetBool(EntitlementKeys.WifiInfo));
        Assert.All(EntitlementKeys.Common, e => Assert.NotEmpty(e.Name));
    }
}

public class PackageManifestTests
{
    // As xtool new writes it.
    private const string NewProject = """
        // swift-tools-version: 6.0

        import PackageDescription

        let package = Package(
            name: "HelloIde",
            platforms: [
                .iOS(.v17),
                .macOS(.v14),
            ],
            products: [
                // An xtool project should contain exactly one library product,
                // representing the main app.
                .library(
                    name: "HelloIde",
                    targets: ["HelloIde"]
                ),
            ],
            targets: [
                .target(
                    name: "HelloIde"
                ),
            ]
        )
        """;

    private const string WithDependencies = """
        // swift-tools-version:5.9
        import PackageDescription

        // .package(url: "https://example.com/commented-out.git", from: "9.9.9"),
        let package = Package(
            name: "Deps",
            platforms: [.iOS("16.4")],
            products: [
                .library(name: "Deps", targets: ["Deps"]),
                .library(name: "DepsWidget", targets: ["DepsWidget"]),
            ],
            dependencies: [
                .package(url: "https://github.com/example/from.git", from: "1.2.0"), // trailing ( comment
                .package(url: "https://github.com/example/exact", exact: "2.0.1"),
                .package(url: "https://github.com/example/Branch.git", branch: "main"),
                .package(url: "https://github.com/example/revision.git", revision: "0123abcd"),
                .package(url: "https://github.com/example/range.git", "1.0.0"..<"3.0.0"),
                .package(url: "https://github.com/example/closed.git", "1.0.0"..."1.4.0"),
                .package(
                    url: "git@github.com:example/major.git",
                    .upToNextMajor(from: "4.0.0")
                ),
                .package(url: "https://github.com/example/minor.git", .upToNextMinor(from: "0.5.1")),
                .package(name: "Legacy", url: "https://github.com/example/legacy.git", .exact("0.0.9")),
                /* .package(url: "https://example.com/block-comment.git", from: "1.0.0"), */
                .package(path: "../LocalKit"),
                .package(id: "example.registry-kit", from: "1.0.0"),
            ],
            targets: [
                .target(name: "Deps", dependencies: [.product(name: "From", package: "from")]),
            ]
        )
        """;

    [Fact]
    public void Reads_a_new_xtool_project()
    {
        var manifest = PackageManifest.Parse(NewProject);
        Assert.Equal("HelloIde", manifest.Name);
        Assert.Equal("6.0", manifest.ToolsVersion);
        Assert.Equal("17.0", manifest.IosDeploymentTarget);
        Assert.Equal(1, manifest.IosPlatformCount);
        Assert.Equal(["HelloIde"], manifest.Libraries);
        Assert.Empty(manifest.Dependencies);
    }

    [Fact]
    public void Reads_every_kind_of_dependency()
    {
        var manifest = PackageManifest.Parse(WithDependencies);
        Assert.Equal("Deps", manifest.Name);
        Assert.Equal("5.9", manifest.ToolsVersion);
        Assert.Equal("16.4", manifest.IosDeploymentTarget);
        Assert.Equal(["Deps", "DepsWidget"], manifest.Libraries);

        var deps = manifest.Dependencies;
        Assert.Equal(11, deps.Count);
        Assert.Equal(new PackageRequirement(RequirementKind.UpToNextMajor, "1.2.0"), deps[0].Requirement);
        Assert.Equal("https://github.com/example/from.git", deps[0].Url);
        Assert.Equal("from", deps[0].Identity);
        Assert.Equal(13, deps[0].Line);
        Assert.Equal(new PackageRequirement(RequirementKind.Exact, "2.0.1"), deps[1].Requirement);
        Assert.Equal("exact", deps[1].Identity);
        Assert.Equal(new PackageRequirement(RequirementKind.Branch, "main"), deps[2].Requirement);
        Assert.Equal("branch", deps[2].Identity);
        Assert.Equal(new PackageRequirement(RequirementKind.Revision, "0123abcd"), deps[3].Requirement);
        Assert.Equal(new PackageRequirement(RequirementKind.Range, "1.0.0", "3.0.0"), deps[4].Requirement);
        Assert.Equal("1.0.0 ..< 3.0.0", deps[4].Requirement.ToString());
        Assert.Equal(new PackageRequirement(RequirementKind.ClosedRange, "1.0.0", "1.4.0"), deps[5].Requirement);
        Assert.Equal(new PackageRequirement(RequirementKind.UpToNextMajor, "4.0.0"), deps[6].Requirement);
        Assert.Equal("major", deps[6].Identity);
        Assert.Equal(new PackageRequirement(RequirementKind.UpToNextMinor, "0.5.1"), deps[7].Requirement);
        Assert.Equal(new PackageRequirement(RequirementKind.Exact, "0.0.9"), deps[8].Requirement);
        Assert.Equal("Legacy", deps[8].Name);
        Assert.Equal(RequirementKind.Local, deps[9].Requirement.Kind);
        Assert.Equal("../LocalKit", deps[9].Location);
        Assert.Equal("localkit", deps[9].Identity);
        Assert.Equal("example.registry-kit", deps[10].RegistryId);
        Assert.Equal(new PackageRequirement(RequirementKind.UpToNextMajor, "1.0.0"), deps[10].Requirement);
    }

    [Fact]
    public void Sets_the_deployment_target_keeping_the_style()
    {
        var edit = PackageManifest.SetIosDeploymentTarget(NewProject, "18.0");
        Assert.True(edit.Succeeded);
        Assert.Equal(NewProject.Replace(".iOS(.v17)", ".iOS(.v18)"), edit.Text);
        Assert.Equal("18.0", PackageManifest.Parse(edit.Text).IosDeploymentTarget);

        // No .v17_4 case: a minor version is written as a string.
        Assert.Equal(NewProject.Replace(".iOS(.v17)", ".iOS(\"17.4\")"), PackageManifest.SetIosDeploymentTarget(NewProject, "17.4").Text);
        Assert.Equal(NewProject.Replace(".iOS(.v17)", ".iOS(.v16)"), PackageManifest.SetIosDeploymentTarget(NewProject, "16").Text);

        // A string stays a string.
        var strings = PackageManifest.SetIosDeploymentTarget(WithDependencies, "17");
        Assert.Equal(WithDependencies.Replace(".iOS(\"16.4\")", ".iOS(\"17.0\")"), strings.Text);

        // .v18 needs tools 6.0.
        var old = NewProject.Replace("swift-tools-version: 6.0", "swift-tools-version: 5.9");
        Assert.Equal(old.Replace(".iOS(.v17)", ".iOS(\"18.0\")"), PackageManifest.SetIosDeploymentTarget(old, "18.0").Text);
    }

    [Theory]
    [InlineData("platforms: [.macOS(.v14)]", "no .iOS")]
    [InlineData("platforms: [.iOS(.v17)]\n#if X\nlet p = [.iOS(.v16)]\n#endif", "more than one")]
    [InlineData("platforms: [.iOS(minimum)]", "isn't a plain version")]
    public void Refuses_deployment_targets_it_cant_edit(string platforms, string reason)
    {
        var text = "// swift-tools-version: 6.0\nlet package = Package(name: \"A\", " + platforms + ")\n";
        var edit = PackageManifest.SetIosDeploymentTarget(text, "18.0");
        Assert.False(edit.Succeeded);
        Assert.Equal(text, edit.Text);
        Assert.Contains(reason, edit.Error);
    }

    [Fact]
    public void Refuses_a_bad_version()
    {
        Assert.False(PackageManifest.SetIosDeploymentTarget(NewProject, "seventeen").Succeeded);
        Assert.False(PackageManifest.SetIosDeploymentTarget(NewProject, "17.0.0.1").Succeeded);
    }

    [Fact]
    public void Commented_out_platform_is_ignored()
    {
        var text = NewProject.Replace(".macOS(.v14),", "// .iOS(.v15),\n        /* .iOS(.v14) */");
        Assert.Equal(1, PackageManifest.Parse(text).IosPlatformCount);
        Assert.True(PackageManifest.SetIosDeploymentTarget(text, "18.0").Succeeded);
    }

    [Theory]
    [InlineData("https://github.com/apple/swift-collections.git", "swift-collections")]
    [InlineData("https://github.com/Example/Kit/", "kit")]
    [InlineData("git@github.com:example/Thing.git", "thing")]
    [InlineData("../LocalKit", "localkit")]
    [InlineData("example.registry-kit", "example.registry-kit")]
    public void Identities(string location, string identity)
    {
        Assert.Equal(identity, PackageManifest.IdentityFor(location));
    }
}

public class PackageResolvedTests
{
    private const string V1 = """
        {
          "object": {
            "pins": [
              {
                "package": "Collections",
                "repositoryURL": "https://github.com/apple/swift-collections.git",
                "state": { "branch": null, "revision": "aaaa1111", "version": "1.1.0" }
              },
              {
                "package": "Tip",
                "repositoryURL": "https://github.com/example/tip",
                "state": { "branch": "main", "revision": "bbbb2222", "version": null }
              }
            ]
          },
          "version": 1
        }
        """;

    private const string V2 = """
        {
          "pins" : [
            {
              "identity" : "swift-collections",
              "kind" : "remoteSourceControl",
              "location" : "https://github.com/apple/swift-collections.git",
              "state" : { "revision" : "aaaa1111", "version" : "1.1.0" }
            },
            {
              "identity" : "registry-kit",
              "kind" : "registry",
              "location" : "example.registry-kit",
              "state" : { "version" : "1.0.2" }
            }
          ],
          "version" : 2
        }
        """;

    private const string V3 = """
        {
          "originHash" : "0f1e2d3c",
          "pins" : [
            {
              "identity" : "tip",
              "kind" : "remoteSourceControl",
              "location" : "https://github.com/example/tip",
              "state" : { "branch" : "main", "revision" : "bbbb2222" }
            },
            { "kind" : "broken" },
          ],
          "version" : 3
        }
        """;

    [Fact]
    public void Version_1()
    {
        var resolved = PackageResolved.Parse(V1);
        Assert.Equal(1, resolved.Version);
        Assert.Equal(2, resolved.Pins.Count);
        Assert.Equal(new ResolvedPin("swift-collections", "https://github.com/apple/swift-collections.git", null, "1.1.0", null, "aaaa1111"), resolved.Pins[0]);
        Assert.Equal(new ResolvedPin("tip", "https://github.com/example/tip", null, null, "main", "bbbb2222"), resolved.Pins[1]);
    }

    [Fact]
    public void Version_2()
    {
        var resolved = PackageResolved.Parse(V2);
        Assert.Equal(2, resolved.Version);
        Assert.Null(resolved.OriginHash);
        Assert.Equal(new ResolvedPin("swift-collections", "https://github.com/apple/swift-collections.git", "remoteSourceControl", "1.1.0", null, "aaaa1111"), resolved.Pins[0]);
        Assert.Equal(new ResolvedPin("registry-kit", "example.registry-kit", "registry", "1.0.2", null, null), resolved.Pins[1]);
    }

    [Fact]
    public void Version_3_skips_broken_pins()
    {
        var resolved = PackageResolved.Parse(V3);
        Assert.Equal(3, resolved.Version);
        Assert.Equal("0f1e2d3c", resolved.OriginHash);
        var pin = Assert.Single(resolved.Pins);
        Assert.Equal("main", pin.Branch);
        Assert.Null(pin.Version);
    }

    [Fact]
    public void Pins_match_manifest_dependencies_by_identity()
    {
        var manifest = PackageManifest.Parse("""
            let package = Package(name: "A", dependencies: [
                .package(url: "https://github.com/apple/swift-collections", from: "1.0.0"),
            ])
            """);
        var pin = PackageResolved.Parse(V2).Find(manifest.Dependencies[0].Identity);
        Assert.Equal("1.1.0", pin?.Version);
        Assert.Null(PackageResolved.Parse(V2).Find("missing"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"version\": 2 }")]
    [InlineData("{ not json")]
    public void Rejects_what_isnt_package_resolved(string json)
    {
        Assert.Throws<FormatException>(() => PackageResolved.Parse(json));
        Assert.False(PackageResolved.TryParse(json, out var resolved));
        Assert.Null(resolved);
    }
}
