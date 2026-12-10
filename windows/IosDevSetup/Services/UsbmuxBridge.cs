using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace IosDevSetup.Services;

/// <summary>
/// Lets WSL reach Apple Mobile Device Service on Windows. usbipd can't be used for the device:
/// it stalls the iPad's USB link during app installs (xtool issue #19). Windows keeps the device,
/// and usbmux-bridge.py in WSL serves /var/run/usbmuxd, carrying each client connection over its
/// stdin/stdout to here, where it is connected to 127.0.0.1:27015. WSL in NAT mode can't reach
/// Windows' localhost directly, and this needs no administrator rights or firewall rule.
/// The bridge lives as long as the app (its wsl.exe also keeps WSL running).
/// </summary>
public static class UsbmuxBridge
{
    public const int ServicePort = 27015;

    // Frame kinds (see usbmux-bridge.py): kind (1 byte) + id (4) + length (4), big endian.
    private const byte Opened = (byte)'O', Data = (byte)'D', Closed = (byte)'C';
    private const int HeaderSize = 9;

    private static readonly object Gate = new();
    private static Session? _session;

    public static bool Running
    {
        get { if (Borrowed) return true; lock (Gate) return _session?.Alive == true; }
    }

    /// <summary>The last message the bridge printed, or why it couldn't start.</summary>
    public static string? LastMessage { get; private set; }

    /// <summary>IOSDEVSETUP_NO_BRIDGE=1: use the bridge another copy of the app serves (for trying a
    /// build next to the copy in use, which would otherwise lose its link).</summary>
    private static readonly bool Borrowed = Environment.GetEnvironmentVariable("IOSDEVSETUP_NO_BRIDGE") == "1";

    /// <summary>Starts the bridge unless it is already running for this distro.</summary>
    public static void EnsureRunning(string distro)
    {
        if (Borrowed)
        {
            LastMessage = "Using the link of another copy of the app (IOSDEVSETUP_NO_BRIDGE).";
            return;
        }
        lock (Gate)
        {
            if (_session is { Alive: true } s && s.Distro == distro) return;
            _session?.Stop();
            _session = null;
            try
            {
                var script = Scripts.ExtractForWsl(Scripts.Bridge);
                _session = new Session(distro, script);
            }
            catch (Exception ex)
            {
                LastMessage = "Could not start the bridge: " + ex.Message;
            }
        }
    }

    /// <summary>Waits until the bridge serves the socket (or the timeout passes).</summary>
    public static Task WaitReadyAsync(TimeSpan timeout)
    {
        Session? session;
        lock (Gate) session = _session;
        return session == null ? Task.CompletedTask : session.Ready.WaitAsync(timeout).ContinueWith(_ => { });
    }

    public static void Restart(string distro)
    {
        Stop();
        EnsureRunning(distro);
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _session?.Stop();
            _session = null;
        }
    }

    private sealed class Session
    {
        private readonly Process _process;
        private readonly Stream _toWsl;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly ConcurrentDictionary<uint, Connection> _connections = new();

        public string Distro { get; }
        public bool Alive => !_process.HasExited;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Ready => _ready.Task;

        public Session(string distro, string scriptWslPath)
        {
            Distro = distro;
            var psi = new ProcessStartInfo(Wsl.Exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[] { "-d", distro, "-u", "root", "--", "python3", scriptWslPath })
                psi.ArgumentList.Add(arg);
            psi.Environment["WSL_UTF8"] = "1";
            _process = Process.Start(psi) ?? throw new InvalidOperationException("wsl.exe did not start");
            _toWsl = _process.StandardInput.BaseStream;
            _ = Task.Run(ReadFramesAsync);
            _ = Task.Run(ReadMessagesAsync);
        }

        public void Stop()
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
            AbortAll();
        }

        private void AbortAll()
        {
            foreach (var id in _connections.Keys)
                if (_connections.TryRemove(id, out var c)) c.Abort();
        }

        private async Task ReadMessagesAsync()
        {
            try
            {
                string? line;
                while ((line = await _process.StandardError.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    if (line.Trim().Length == 0) continue;
                    LastMessage = line.Trim();
                    if (line.Contains("bridge ready", StringComparison.Ordinal)) _ready.TrySetResult();
                }
            }
            catch { }
            _ready.TrySetResult(); // exited: nobody should keep waiting
        }

        private async Task ReadFramesAsync()
        {
            var input = _process.StandardOutput.BaseStream;
            var header = new byte[HeaderSize];
            try
            {
                while (true)
                {
                    await input.ReadExactlyAsync(header).ConfigureAwait(false);
                    var kind = header[0];
                    var id = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
                    var size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5));
                    var payload = size > 0 ? new byte[size] : [];
                    if (size > 0) await input.ReadExactlyAsync(payload).ConfigureAwait(false);

                    switch (kind)
                    {
                        case Opened:
                            var connection = new Connection(this, id);
                            _connections[id] = connection;
                            connection.Start();
                            break;
                        case Data when _connections.TryGetValue(id, out var open):
                            open.Enqueue(payload);
                            break;
                        case Closed when _connections.TryRemove(id, out var gone):
                            gone.CloseFromWsl();
                            break;
                    }
                }
            }
            catch (EndOfStreamException) { }
            catch (Exception ex) { LastMessage = "Bridge stopped: " + ex.Message; }
            finally { AbortAll(); }
        }

        /// <summary>Removes a connection; true if WSL still had it open (so it must be told).</summary>
        public bool Forget(uint id) => _connections.TryRemove(id, out _);

        public async Task SendAsync(byte kind, uint id, ReadOnlyMemory<byte> payload = default)
        {
            var header = new byte[HeaderSize];
            header[0] = kind;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), id);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(5), payload.Length);
            await _writeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await _toWsl.WriteAsync(header).ConfigureAwait(false);
                if (!payload.IsEmpty) await _toWsl.WriteAsync(payload).ConfigureAwait(false);
                await _toWsl.FlushAsync().ConfigureAwait(false);
            }
            catch { } // the bridge is gone; ReadFramesAsync cleans up
            finally { _writeLock.Release(); }
        }
    }

    /// <summary>One usbmuxd client in WSL, connected to Apple Mobile Device Service.</summary>
    private sealed class Connection(Session session, uint id)
    {
        private readonly Channel<byte[]> _toService =
            Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        private readonly TcpClient _tcp = new() { NoDelay = true };

        public void Start() => _ = Task.Run(RunAsync);

        public void Enqueue(byte[] data) => _toService.Writer.TryWrite(data);

        /// <summary>The client in WSL hung up: send what is queued, then close.</summary>
        public void CloseFromWsl() => _toService.Writer.TryComplete();

        public void Abort()
        {
            _toService.Writer.TryComplete();
            _tcp.Dispose();
        }

        private async Task RunAsync()
        {
            try
            {
                await _tcp.ConnectAsync(IPAddress.Loopback, UsbmuxBridge.ServicePort).ConfigureAwait(false);
            }
            catch
            {
                await FinishAsync().ConfigureAwait(false); // service not running: the client sees the socket close
                return;
            }

            var stream = _tcp.GetStream();
            var toService = Task.Run(async () =>
            {
                try
                {
                    await foreach (var chunk in _toService.Reader.ReadAllAsync().ConfigureAwait(false))
                        await stream.WriteAsync(chunk).ConfigureAwait(false);
                }
                catch { }
                _tcp.Dispose(); // ends the read loop below
            });

            var buffer = new byte[65536];
            try
            {
                int read;
                while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                    await session.SendAsync(Data, id, buffer.AsMemory(0, read)).ConfigureAwait(false);
            }
            catch { }
            await FinishAsync().ConfigureAwait(false);
            await toService.ConfigureAwait(false);
        }

        private async Task FinishAsync()
        {
            _toService.Writer.TryComplete();
            _tcp.Dispose();
            if (session.Forget(id)) await session.SendAsync(Closed, id).ConfigureAwait(false);
        }
    }
}
