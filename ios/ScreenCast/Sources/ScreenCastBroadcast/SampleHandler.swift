import CoreImage
import ImageIO
import OSLog
import ReplayKit

/// Receives the screen from iOS while the broadcast runs and serves it as JPEG frames to the PC.
/// The Info.plist names this class as the extension's principal class.
@objc(SampleHandler)
final class SampleHandler: RPBroadcastSampleHandler {
    private let server = FrameServer(port: StreamProtocol.port)
    private let encoder = FrameEncoder()
    private var lastFrameTime: CFAbsoluteTime = 0
    private var lastOrientation: CGImagePropertyOrientation?
    private let log = Logger(subsystem: "ScreenCast", category: "broadcast")

    override func broadcastStarted(withSetupInfo setupInfo: [String: NSObject]?) {
        do {
            try server.start()
        } catch {
            finishBroadcastWithError(NSError(domain: "ScreenCast", code: 1, userInfo: [
                NSLocalizedDescriptionKey: "Couldn't open the stream for the PC: \(error.localizedDescription)",
            ]))
        }
    }

    override func broadcastFinished() {
        server.stop()
    }

    override func processSampleBuffer(_ sampleBuffer: CMSampleBuffer, with sampleBufferType: RPSampleBufferType) {
        // Only encode when a PC is connected and ready for the next frame.
        guard sampleBufferType == .video, server.wantsFrame else { return }
        let now = CFAbsoluteTimeGetCurrent()
        guard now - lastFrameTime >= 1.0 / StreamProtocol.maxFramesPerSecond,
              let pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer)
        else { return }

        let reported = (CMGetAttachment(sampleBuffer, key: RPVideoSampleOrientationKey as CFString,
                                        attachmentModeOut: nil) as? NSNumber)
            .flatMap { CGImagePropertyOrientation(rawValue: $0.uint32Value) } ?? .up
        if reported != lastOrientation {
            lastOrientation = reported
            log.info("orientation \(reported.rawValue), buffer \(CVPixelBufferGetWidth(pixelBuffer))x\(CVPixelBufferGetHeight(pixelBuffer))")
        }
        guard let jpeg = encoder.jpeg(from: pixelBuffer, orientation: Self.upright(reported)) else { return }
        lastFrameTime = now
        server.send(jpeg)
    }

    /// The transform that makes the frame upright. ReplayKit reports how the screen is turned, which
    /// is the inverse of the EXIF orientation `CIImage.oriented(_:)` expects: the quarter turns swap,
    /// the other values are their own inverse. (Applied as is, landscape frames come out upside down.)
    static func upright(_ reported: CGImagePropertyOrientation) -> CGImagePropertyOrientation {
        switch reported {
        case .left: .right
        case .right: .left
        default: reported
        }
    }
}

/// Scales the screen down and encodes it as JPEG. Broadcast extensions have a small memory
/// budget, so one context is reused and intermediates are not cached.
final class FrameEncoder {
    private let context = CIContext(options: [.cacheIntermediates: false])
    private let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!

    func jpeg(from pixelBuffer: CVPixelBuffer, orientation: CGImagePropertyOrientation) -> Data? {
        var image = CIImage(cvPixelBuffer: pixelBuffer).oriented(orientation)
        let longest = max(image.extent.width, image.extent.height)
        let scale = min(1, StreamProtocol.maxLongSide / longest)
        if scale < 1 {
            image = image.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        }
        return context.jpegRepresentation(of: image, colorSpace: colorSpace, options: [
            CIImageRepresentationOption(rawValue: kCGImageDestinationLossyCompressionQuality as String): StreamProtocol.jpegQuality,
        ])
    }
}
