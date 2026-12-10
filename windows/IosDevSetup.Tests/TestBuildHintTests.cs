using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>`swift test` runs on Linux: an app file that imports SwiftUI stops the tests building.</summary>
public class TestBuildHintTests
{
    private static Issue Error(string message, string? file) => new() { Severity = IssueSeverity.Error, Message = message, File = file };

    [Fact]
    public void A_missing_swiftui_names_the_file_and_the_fix()
    {
        var hint = TestBuildHint.For([Error("no such module 'SwiftUI'", @"C:\P\Sources\App\SettingsView.swift")]);

        Assert.NotNull(hint);
        Assert.Contains("SettingsView.swift", hint);
        Assert.Contains("SwiftUI", hint);
        Assert.Contains("#if canImport(SwiftUI)", hint);
        Assert.Contains("Linux", hint);
    }

    [Fact]
    public void Several_files_and_frameworks_are_listed_once_each()
    {
        var hint = TestBuildHint.For([
            Error("no such module 'SwiftUI'", @"C:\P\Sources\App\A.swift"),
            Error("no such module 'UIKit'", @"C:\P\Sources\App\B.swift"),
            Error("no such module 'SwiftUI'", @"C:\P\Sources\App\A.swift"),
        ])!;

        Assert.Contains("A.swift and B.swift", hint);
        Assert.Contains("SwiftUI and UIKit", hint);
        Assert.Equal(1, CountOf(hint, "A.swift"));
    }

    [Fact]
    public void A_missing_package_is_not_this_trap()
    {
        Assert.Null(TestBuildHint.For([Error("no such module 'Alamofire'", @"C:\P\Sources\App\A.swift")]));
    }

    [Fact]
    public void Other_errors_and_warnings_give_no_hint()
    {
        Assert.Null(TestBuildHint.For([Error("cannot find 'x' in scope", @"C:\P\Sources\App\A.swift")]));
        Assert.Null(TestBuildHint.For([new Issue { Severity = IssueSeverity.Warning, Message = "no such module 'SwiftUI'" }]));
        Assert.Null(TestBuildHint.For([]));
    }

    private static int CountOf(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;
}
