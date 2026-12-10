namespace IosDevSetup.Services;

/// <summary>What New project adds to xtool's template.</summary>
public static class ProjectTemplates
{
    public const string GitIgnore = """
        # Build output (SwiftPM and xtool)
        .build/
        .swiftpm/
        xtool/
        *.ipa
        # Editors
        .DS_Store
        # iOS Dev Setup's VS Code tasks name this PC's copy of the app
        .vscode/tasks.json

        """;

    /// <summary>
    /// Turns xtool's app into app + Core library + tests. The app's SwiftUI files are wrapped in
    /// #if canImport(SwiftUI) so that `swift test` (Linux, in WSL) builds the package; on iOS nothing changes.
    /// </summary>
    public static void AddTestedCore(string folder, string name)
    {
        File.WriteAllText(Path.Combine(folder, "Package.swift"), $$"""
            // swift-tools-version: 6.0

            import PackageDescription

            let package = Package(
                name: "{{name}}",
                platforms: [
                    .iOS(.v17),
                ],
                products: [
                    .library(name: "{{name}}", targets: ["{{name}}"]),
                ],
                targets: [
                    // The app (SwiftUI): built for the device by xtool.
                    .target(name: "{{name}}", dependencies: ["{{name}}Core"], swiftSettings: [.swiftLanguageMode(.v5)]),
                    // Logic without UIKit or SwiftUI: `swift test` runs its tests in WSL (Product > Test).
                    .target(name: "{{name}}Core"),
                    .testTarget(name: "{{name}}CoreTests", dependencies: ["{{name}}Core"]),
                ]
            )

            """.ReplaceLineEndings("\n"));

        foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, "Sources", name), "*.swift"))
        {
            var text = File.ReadAllText(file);
            if (text.Contains("#if canImport(SwiftUI)", StringComparison.Ordinal)) continue;
            File.WriteAllText(file, "#if canImport(SwiftUI)\n" + text.TrimEnd() + "\n#endif\n");
        }

        var core = Directory.CreateDirectory(Path.Combine(folder, "Sources", name + "Core")).FullName;
        File.WriteAllText(Path.Combine(core, "Counter.swift"), """
            /// Logic of the app that doesn't need the screen: it can be tested on Windows (swift test in WSL).
            public struct Counter: Equatable, Sendable {
                public private(set) var value = 0
                public let step: Int

                public init(step: Int = 1) {
                    self.step = step
                }

                public mutating func increment() {
                    value += step
                }

                public mutating func reset() {
                    value = 0
                }
            }

            """.ReplaceLineEndings("\n"));

        var tests = Directory.CreateDirectory(Path.Combine(folder, "Tests", name + "CoreTests")).FullName;
        File.WriteAllText(Path.Combine(tests, "CounterTests.swift"), $$"""
            import Testing
            @testable import {{name}}Core

            @Test func incrementAddsTheStep() {
                var counter = Counter(step: 2)
                counter.increment()
                counter.increment()
                #expect(counter.value == 4)
            }

            @Test func resetGoesBackToZero() {
                var counter = Counter()
                counter.increment()
                counter.reset()
                #expect(counter.value == 0)
            }

            """.ReplaceLineEndings("\n"));
    }
}
