using System.Text.RegularExpressions;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The scripts the app runs in Ubuntu, read as text.</summary>
public class ScriptTests
{
    private static IEnumerable<(string Name, int Line, string Text)> Lines() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "App", "Scripts"), "*.sh")
            .SelectMany(f => File.ReadAllLines(f).Select((text, i) => (Path.GetFileName(f), i + 1, text)));

    [Fact]
    public void The_scripts_are_found()
    {
        Assert.Contains(Lines(), l => l.Name == "launch-app.sh");
    }

    [Fact]
    public void No_script_uses_a_fixed_file_name_in_tmp()
    {
        // The scripts run as root and two can run at once (a Run and the device panel): a fixed name
        // is shared between them, and left behind owned by root. mktemp gives each run its own file.
        var fixedNames = Lines()
            .Where(l => !l.Text.TrimStart().StartsWith('#'))
            .Where(l => Regex.IsMatch(l.Text, @"/tmp(/[A-Za-z0-9_.-]|\s|;|$)"))
            .Select(l => $"{l.Name}:{l.Line}: {l.Text.Trim()}")
            .ToList();
        Assert.True(fixedNames.Count == 0, string.Join("\n", fixedNames));
    }

    [Fact]
    public void Launch_arguments_are_quoted_for_shlex()
    {
        // pymobiledevice3 dvt launch takes "bundle arg..." as one string and splits it with Python's shlex.split,
        // which doesn't read bash's $'\n' quoting: printf %q cut arguments holding a line break or a tab.
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App", "Scripts", "launch-app.sh"));
        Assert.DoesNotContain("printf '%q'", script);
        Assert.Matches(@"(?m)^launch=\$\(python3 -c .*shlex\.quote.*""\$bundle"" ""\$@""\)$", script);
    }

    private static string Install() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App", "Scripts", "wsl-install.sh"));

    [Fact]
    public void The_installer_downloads_set_versions_never_the_latest()
    {
        var script = Install();
        Assert.DoesNotContain("releases/latest", script);
        Assert.DoesNotContain("swiftly-$(uname -m).tar.gz", script);
        Assert.Matches(@"(?m)^XTOOL_VERSION=\d+\.\d+\.\d+$", script);
        Assert.Matches(@"(?m)^SWIFTLY_VERSION=\d+\.\d+\.\d+$", script);
        Assert.Matches(@"(?m)^SWIFT_VERSION=\d+\.\d+\.\d+$", script);
        Assert.Matches(@"(?m)^PYMOBILEDEVICE3_VERSION=\d+\.\d+\.\d+$", script);
        Assert.Contains("\"pymobiledevice3==$PYMOBILEDEVICE3_VERSION\"", script);
        Assert.Contains("swiftly install \"$SWIFT_VERSION\"", script);
    }

    [Fact]
    public void The_installer_checks_each_download_against_a_known_hash()
    {
        var script = Install();
        // Every download goes through the function that checks its SHA-256, for both kinds of PC.
        var downloads = Regex.Matches(script, @"(?m)^(?!\s*#).*\bcurl -").Count;
        Assert.Equal(1, downloads);   // the one inside download()
        foreach (var name in new[] { "xtool-x86_64", "xtool-aarch64", "swiftly-x86_64", "swiftly-aarch64" })
            Assert.Matches($@"{name}\) echo [0-9a-f]{{64}};;", script);
    }

    [Fact]
    public void Screen_command_mounts_then_execs_serve_web()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App", "Scripts", "device-tools.sh"));
        var start = script.IndexOf("  screen)", StringComparison.Ordinal);
        Assert.True(start >= 0, "no screen) case");
        var body = script[start..script.IndexOf(";;", start, StringComparison.Ordinal)];
        var mount = body.IndexOf("mount_image", StringComparison.Ordinal);
        var exec = Regex.Match(body, @"(?m)^\s*exec ""\$P"" developer core-device display serve-web .*--bind 127\.0\.0\.1 .*--password ""\$3"" .*--no-audio .*--userspace");
        Assert.True(mount >= 0, "no mount_image");
        Assert.True(exec.Success, "no serve-web exec line");
        Assert.True(mount < exec.Index);
        Assert.Contains("${4:+--udid \"$4\"}", body[exec.Index..]);
        var rm = body.IndexOf("rm -f \"$err\"", StringComparison.Ordinal);
        Assert.True(rm >= 0 && rm < exec.Index, "rm -f $err must precede exec");
    }
}
