// swift-tools-version: 6.0

// ScreenCast: shows this device's screen in iOS Dev Setup (Screen page) over the USB cable.
// Built with xtool: the first library is the app, the second its broadcast upload extension.

import PackageDescription

let package = Package(
    name: "ScreenCast",
    platforms: [
        .iOS(.v17),
    ],
    products: [
        .library(name: "ScreenCast", targets: ["ScreenCast"]),
        .library(name: "ScreenCastBroadcast", targets: ["ScreenCastBroadcast"]),
    ],
    targets: [
        .target(
            name: "ScreenCast",
            swiftSettings: [.swiftLanguageMode(.v5)]
        ),
        .target(
            name: "ScreenCastBroadcast",
            swiftSettings: [.swiftLanguageMode(.v5)],
            linkerSettings: [
                // iOS creates SampleHandler by name (NSExtensionPrincipalClass), so no code refers
                // to it and the linker would leave the extension empty. -ObjC keeps every
                // Objective-C class, SampleHandler included.
                .unsafeFlags(["-Xlinker", "-ObjC"]),
            ]
        ),
    ]
)
