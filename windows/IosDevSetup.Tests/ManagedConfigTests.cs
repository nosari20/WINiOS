using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The plist file Run passes as -com.apple.configuration.managed: one line, typed like an MDM's.</summary>
public class ManagedConfigTests
{
    // Like MDMContacts' Config/ManagedAppConfig.plist: CRLF, a comment with an apostrophe, the DOCTYPE, tabs.
    private const string MdmFile =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
        "<!--\r\n  Paste the <dict> content into your MDM's \"App Configuration\" field.\r\n-->\r\n" +
        "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\r\n" +
        "<plist version=\"1.0\">\r\n<dict>\r\n" +
        "\t<key>directoryTitle</key>\r\n\t<string>Important Numbers</string>\r\n" +
        "\t<key>allowContactsSync</key>\r\n\t<true/>\r\n" +
        "\t<!-- how many -->\r\n" +
        "\t<key>count</key>\r\n\t<integer>3</integer>\r\n" +
        "\t<key>contacts</key>\r\n\t<array>\r\n\t\t<dict>\r\n" +
        "\t\t\t<key>id</key>\r\n\t\t\t<string>security</string>\r\n" +
        "\t\t</dict>\r\n\t</array>\r\n" +
        "</dict>\r\n</plist>\r\n";

    private static string Dict(string body) => "<plist version=\"1.0\"><dict>" + body + "</dict></plist>";

    [Fact]
    public void Compact_drops_comments_and_layout_and_keeps_types()
    {
        Assert.Equal(
            Dict("<key>directoryTitle</key><string>Important Numbers</string>" +
                 "<key>allowContactsSync</key><true/>" +
                 "<key>count</key><integer>3</integer>" +
                 "<key>contacts</key><array><dict><key>id</key><string>security</string></dict></array>"),
            ManagedConfig.Compact(MdmFile));
    }

    [Fact]
    public void Compact_keeps_text_exactly()
    {
        var xml = "<plist version=\"1.0\">\n<dict>\n" +
                  "<key>spaces</key>\n<string>  </string>\n" +
                  "<key>lines</key>\n<string>a\nb\tc\r\nd</string>\n" +
                  "<key>marks</key>\n<string>Tom &amp; Jerry's &lt;b&gt; \"x\"</string>\n" +
                  "<key>empty</key>\n<string></string>\n" +
                  "</dict>\n</plist>";

        // XML reads CRLF as LF; line breaks and tabs become character references, so the result is one line.
        Assert.Equal(
            Dict("<key>spaces</key><string>  </string>" +
                 "<key>lines</key><string>a&#10;b&#9;c&#10;d</string>" +
                 "<key>marks</key><string>Tom &amp; Jerry's &lt;b&gt; \"x\"</string>" +
                 "<key>empty</key><string/>"),
            ManagedConfig.Compact(xml));
    }

    [Fact]
    public void Compact_keeps_every_value_type()
    {
        var body = "<key>i</key><integer>-4</integer><key>r</key><real>1.5</real><key>f</key><false/>" +
                   "<key>d</key><date>2026-12-11T10:00:00Z</date><key>b</key><data>AAEC</data>" +
                   "<key>a</key><array/><key>n</key><dict/>";
        Assert.Equal(Dict(body), ManagedConfig.Compact(Dict(body)));
    }

    [Theory]
    [InlineData("<key>a</key><foo>1</foo>", "<foo>")]
    [InlineData("<key>a</key>", "<key>")]
    [InlineData("<string>x</string>", "<string>")]
    [InlineData("<key>a</key><string>x<b/></string>", "<string>")]
    [InlineData("<key>a</key><true>yes</true>", "<true>")]
    [InlineData("loose<key>a</key><string>x</string>", "text")]
    public void Compact_refuses_what_ios_would_not_read_as_a_plist(string body, string named)
    {
        var ex = Assert.Throws<FormatException>(() => ManagedConfig.Compact(Dict(body)));
        Assert.Contains(named, ex.Message);
    }

    // iOS reads the whole argument as a plain string when one value doesn't parse: the app would get nothing.
    [Theory]
    [InlineData("<integer>abc</integer>", "<integer>")]
    [InlineData("<integer>4.5</integer>", "<integer>")]
    [InlineData("<integer></integer>", "<integer>")]
    [InlineData("<real>x</real>", "<real>")]
    [InlineData("<date>yesterday</date>", "<date>")]
    [InlineData("<date>2026-12-11</date>", "<date>")]
    [InlineData("<data>!!</data>", "<data>")]
    public void Compact_refuses_values_ios_cannot_read(string value, string named)
    {
        var ex = Assert.Throws<FormatException>(() => ManagedConfig.Compact(Dict("<key>a</key>" + value)));
        Assert.Contains(named, ex.Message);
    }

    [Fact]
    public void Compact_trims_the_layout_inside_typed_values()
    {
        var xml = Dict("<key>i</key><integer> +42 </integer><key>r</key><real>\n1e3\n</real>" +
                       "<key>d</key><date> 2026-12-11T10:00:00Z </date><key>b</key><data>\n\t\tAAEC\n\t\tAw==\n\t</data>" +
                       "<key>n</key><real>nan</real>");

        Assert.Equal(
            Dict("<key>i</key><integer>+42</integer><key>r</key><real>1e3</real>" +
                 "<key>d</key><date>2026-12-11T10:00:00Z</date><key>b</key><data>AAECAw==</data>" +
                 "<key>n</key><real>nan</real>"),
            ManagedConfig.Compact(xml));
    }

    [Fact]
    public void Compact_refuses_a_top_level_that_isnt_a_dictionary()
    {
        Assert.Throws<FormatException>(() => ManagedConfig.Compact("<plist version=\"1.0\"><array/></plist>"));
        Assert.Throws<FormatException>(() => ManagedConfig.Compact("not xml"));
        Assert.Throws<FormatException>(() => ManagedConfig.Compact("{ a = b; }"));
    }

    [Fact]
    public void Argument_quotes_the_value_for_bash()
    {
        var arg = ManagedConfig.Argument(Dict("<key>who</key><string>Jerry's</string>"));

        Assert.Equal(
            "-com.apple.configuration.managed '<plist version=\"1.0\"><dict><key>who</key><string>Jerry'\\''s</string></dict></plist>'",
            arg);
    }

    [Fact]
    public void Argument_refuses_more_than_the_command_line_can_hold()
    {
        var big = Dict("<key>big</key><string>" + new string('x', ManagedConfig.MaxLength) + "</string>");

        var ex = Assert.Throws<FormatException>(() => ManagedConfig.Argument(big));
        Assert.Contains("30,000", ex.Message);
    }

    [Theory]
    [InlineData(@"Config\ManagedAppConfig.plist", @"C:\src\App\Config\ManagedAppConfig.plist")]
    [InlineData("Config/ManagedAppConfig.plist", @"C:\src\App\Config\ManagedAppConfig.plist")]
    [InlineData(@"..\shared\config.plist", @"C:\src\shared\config.plist")]
    [InlineData(@"D:\configs\test.plist", @"D:\configs\test.plist")]
    [InlineData(@"  Config\a.plist  ", @"C:\src\App\Config\a.plist")]
    public void ResolvePath_reads_paths_relative_to_the_project(string stored, string expected) =>
        Assert.Equal(expected, ManagedConfig.ResolvePath(@"C:\src\App", stored));

    [Theory]
    [InlineData(@"C:\src\App\Config\ManagedAppConfig.plist", @"Config\ManagedAppConfig.plist")]
    [InlineData(@"C:\src\Other\config.plist", @"C:\src\Other\config.plist")]
    [InlineData(@"D:\configs\test.plist", @"D:\configs\test.plist")]
    public void StoredPath_is_relative_inside_the_project_only(string chosen, string expected) =>
        Assert.Equal(expected, ManagedConfig.StoredPath(@"C:\src\App", chosen));

    [Fact]
    public void TopKeys_lists_the_top_dictionary_in_file_order() =>
        Assert.Equal(["directoryTitle", "allowContactsSync", "count", "contacts"], ManagedConfig.TopKeys(MdmFile));
}
