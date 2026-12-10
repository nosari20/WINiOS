import ReplayKit
import SwiftUI

@main
struct ScreenCastApp: App {
    var body: some Scene {
        WindowGroup {
            ContentView()
        }
    }
}

struct ContentView: View {
    var body: some View {
        ScrollView {
            VStack(spacing: 28) {
                Image(systemName: "rectangle.on.rectangle")
                    .font(.system(size: 56, weight: .light))
                    .foregroundStyle(.tint)
                    .padding(.top, 48)

                VStack(spacing: 8) {
                    Text("ScreenCast")
                        .font(.largeTitle.bold())
                    Text("Shows this screen on your PC, in the Screen page of iOS Dev Setup, over the USB cable.")
                        .multilineTextAlignment(.center)
                        .foregroundStyle(.secondary)
                }

                VStack(spacing: 12) {
                    BroadcastButton()
                        .frame(width: 72, height: 72)
                        .background(Circle().fill(.tint.opacity(0.15)))
                    Text("Tap, then **Start Broadcast**")
                        .font(.headline)
                }

                VStack(alignment: .leading, spacing: 14) {
                    Step(number: 1, text: "Connect this device to the PC with the cable.")
                    Step(number: 2, text: "In iOS Dev Setup, open **Screen** and click **Connect**.")
                    Step(number: 3, text: "Start the broadcast here. To stop, tap the red indicator at the top of the screen, or use the Screen Recording control in Control Center.")
                }
                .frame(maxWidth: 480, alignment: .leading)

                Label("The picture only goes through the USB cable to your PC: nothing is sent over the network.",
                      systemImage: "lock")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: 480)
            }
            .padding(24)
            .frame(maxWidth: .infinity)
        }
    }
}

private struct Step: View {
    let number: Int
    let text: LocalizedStringKey

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Text("\(number)")
                .font(.subheadline.bold())
                .frame(width: 26, height: 26)
                .background(Circle().fill(.quaternary))
            Text(text)
        }
    }
}

/// The system broadcast picker, preset to this app's broadcast extension.
private struct BroadcastButton: UIViewRepresentable {
    func makeUIView(context: Context) -> RPSystemBroadcastPickerView {
        let picker = RPSystemBroadcastPickerView(frame: CGRect(x: 0, y: 0, width: 72, height: 72))
        picker.preferredExtension = Self.extensionIdentifier
        picker.showsMicrophoneButton = false
        return picker
    }

    func updateUIView(_ uiView: RPSystemBroadcastPickerView, context: Context) {}

    /// The bundle ID of the extension inside this app (xtool may rewrite IDs when signing).
    private static let extensionIdentifier: String? = {
        guard let plugIns = Bundle.main.builtInPlugInsURL,
              let items = try? FileManager.default.contentsOfDirectory(at: plugIns, includingPropertiesForKeys: nil)
        else { return nil }
        return items
            .filter { $0.pathExtension == "appex" }
            .compactMap { Bundle(url: $0)?.bundleIdentifier }
            .first
    }()
}
