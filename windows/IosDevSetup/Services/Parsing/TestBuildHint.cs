using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// Why `swift test` didn't build, when it is the Linux trap: the tests run on Linux in WSL, `swift test`
/// builds every target of the package, and an app file importing SwiftUI (or another Apple framework)
/// stops it. New projects wrap their SwiftUI files in #if canImport(SwiftUI); the next file the user
/// adds isn't.
/// </summary>
public static partial class TestBuildHint
{
    // Apple frameworks that Linux doesn't have, as `import` names. A missing package is another problem.
    private static readonly HashSet<string> AppleOnly = new(StringComparer.Ordinal)
    {
        "SwiftUI", "UIKit", "Combine", "SwiftData", "CoreData", "MapKit", "AVFoundation", "AVKit", "Photos",
        "PhotosUI", "CoreLocation", "CoreImage", "CoreGraphics", "QuartzCore", "WidgetKit", "ActivityKit",
        "StoreKit", "GameKit", "SpriteKit", "SceneKit", "ARKit", "RealityKit", "CloudKit", "HealthKit",
        "UserNotifications", "WebKit", "Charts", "AppIntents", "CoreML", "Vision", "NaturalLanguage",
        "CoreMotion", "CoreBluetooth", "LocalAuthentication", "AuthenticationServices", "SafariServices",
        "MessageUI", "Contacts", "ContactsUI", "EventKit", "ReplayKit", "Network", "OSLog", "os", "CryptoKit",
        "TipKit", "PassKit", "CoreHaptics", "CoreText", "ImageIO", "MetalKit", "Metal", "GameController",
    };

    /// <summary>What to do about it, naming the files and frameworks; null when it isn't this trap.</summary>
    public static string? For(IEnumerable<Issue> issues)
    {
        var found = issues
            .Where(i => i.IsError)
            .Select(i => (Match: MissingModule().Match(i.Message), i.FileName))
            .Where(x => x.Match.Success && AppleOnly.Contains(x.Match.Groups[1].Value))
            .ToList();
        if (found.Count == 0) return null;

        var modules = found.Select(x => x.Match.Groups[1].Value).Distinct().ToList();
        var files = found.Select(x => x.FileName).Where(f => f.Length > 0).Distinct().ToList();
        var who = files.Count == 0 ? "A file imports" : files.Count == 1 ? $"{files[0]} imports" : $"{Join(files)} import";
        // The compiler stops at the first such file of a target: other files there may import it too.
        return $"{who} {Join(modules)}, which Linux doesn't have, and the tests run on Linux, where swift test builds " +
               $"every target of the package. Wrap each file of that target that imports it in #if canImport({modules[0]}) " +
               "... #endif (the app on the device doesn't change), and keep the code you test in a target that doesn't " +
               "import it (Core in new projects).";
    }

    private static string Join(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    [GeneratedRegex(@"no such module '([^']+)'")]
    private static partial Regex MissingModule();
}
