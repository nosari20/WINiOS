import Foundation
import Network

/// The stream the PC reads (iOS Dev Setup, Services/ScreenCastClient.cs).
///
/// The PC reaches the port through the USB cable: Apple Mobile Device Service on Windows forwards
/// a connection to it (usbmux "Connect"), which arrives on the device's loopback interface. The
/// listener accepts loopback only, so nothing on the network can see the screen.
///
/// On connect the server sends the 4 bytes `SCF1`, then frames: a 4-byte big-endian length
/// followed by that many bytes of JPEG. It serves one client at a time: while one is connected,
/// a new connection gets `BUSY` and is closed. Another app on this device can also reach a
/// loopback port, so this way it can't read the screen unnoticed next to the PC: if it connects
/// first, the PC is refused and says so.
enum StreamProtocol {
    static let port: UInt16 = 52525
    static let magic = Data("SCF1".utf8)
    static let busy = Data("BUSY".utf8)
    static let maxFramesPerSecond = 30.0
    static let maxLongSide: CGFloat = 1280
    static let jpegQuality: CGFloat = 0.6
}

/// Serves the latest frame to the connected PC. While the previous frame is still being sent the
/// next ones are skipped, so a slow link drops frames instead of building up delay.
final class FrameServer {
    private let port: NWEndpoint.Port
    private let queue = DispatchQueue(label: "ScreenCast.FrameServer")
    private var listener: NWListener?
    private var client: NWConnection?   // on `queue`
    private var sending = false         // on `queue`

    private let lock = NSLock()
    private var ready = false           // a client is connected and not sending; under `lock`

    init(port: UInt16) {
        self.port = NWEndpoint.Port(rawValue: port)!
    }

    /// True when the PC is connected and ready for a frame. Safe from any thread.
    var wantsFrame: Bool {
        lock.lock()
        defer { lock.unlock() }
        return ready
    }

    func start() throws {
        let parameters = NWParameters.tcp
        parameters.requiredInterfaceType = .loopback
        parameters.allowLocalEndpointReuse = true
        let listener = try NWListener(using: parameters, on: port)
        listener.newConnectionHandler = { [weak self] connection in self?.accept(connection) }
        listener.start(queue: queue)
        self.listener = listener
    }

    func stop() {
        queue.sync {
            listener?.cancel()
            listener = nil
            client?.cancel()
            client = nil
            updateReady()
        }
    }

    func send(_ jpeg: Data) {
        var frame = Data(capacity: jpeg.count + 4)
        withUnsafeBytes(of: UInt32(jpeg.count).bigEndian) { frame.append(contentsOf: $0) }
        frame.append(jpeg)
        queue.async {
            guard let client = self.client, !self.sending else { return }
            self.write(frame, to: client)
        }
    }

    // MARK: - On `queue`

    private func accept(_ connection: NWConnection) {
        guard client == nil else {
            // Already serving someone: refuse, and let the newcomer know why.
            connection.start(queue: queue)
            connection.send(content: StreamProtocol.busy, isComplete: true, completion: .contentProcessed { _ in
                connection.cancel()
            })
            return
        }
        client = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            switch state {
            case .failed, .cancelled:
                guard let self, let connection, self.client === connection else { return }
                self.client = nil
                self.sending = false
                self.updateReady()
            default:
                break
            }
        }
        connection.start(queue: queue)
        watchForClose(connection)
        write(StreamProtocol.magic, to: connection)
    }

    /// The PC never sends anything; reading only tells us when it goes away, so the next client
    /// isn't refused while the screen is still and no frame send would notice.
    private func watchForClose(_ connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] _, _, isComplete, error in
            if isComplete || error != nil {
                connection.cancel()
            } else {
                self?.watchForClose(connection)
            }
        }
    }

    private func write(_ data: Data, to connection: NWConnection) {
        sending = true
        updateReady()
        connection.send(content: data, completion: .contentProcessed { [weak self] error in
            guard let self, self.client === connection else { return }
            if error != nil {
                connection.cancel()
            } else {
                self.sending = false
                self.updateReady()
            }
        })
    }

    private func updateReady() {
        let value = client != nil && !sending
        lock.lock()
        ready = value
        lock.unlock()
    }
}
