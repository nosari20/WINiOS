using System.Buffers.Binary;

namespace IosDevSetup.Services;

public enum ScreenCastState { Starting, NoService, NoDevice, WaitingForBroadcast, Busy, Streaming, Stopped }

/// <summary>
/// Reads the screen stream of the ScreenCast app (ios/ScreenCast) over USB. The broadcast extension
/// listens on <see cref="DevicePort"/> on the device; Apple Mobile Device Service forwards a
/// connection to it. The stream is "SCF1", then frames: 4-byte big-endian length + JPEG.
/// The extension serves one client at a time; others get "BUSY" (see <see cref="ScreenCastState.Busy"/>).
/// Retries until stopped, so it connects as soon as the broadcast starts and again after it stops.
/// </summary>
public sealed class ScreenCastClient
{
    public const ushort DevicePort = 52525;
    private static readonly byte[] Magic = "SCF1"u8.ToArray();
    private static readonly byte[] Busy = "BUSY"u8.ToArray();
    private const int MaxFrameBytes = 16 << 20;

    private readonly string? _udid;
    private CancellationTokenSource? _cts;

    /// <summary>A JPEG frame (raised on a background thread).</summary>
    public event Action<byte[]>? FrameReceived;

    /// <summary>The connection state and a detail message (raised on a background thread).</summary>
    public event Action<ScreenCastState, string?>? StateChanged;

    public ScreenCastClient(string? udid) => _udid = udid;

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => RunAsync(token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private void Report(ScreenCastState state, string? detail = null) => StateChanged?.Invoke(state, detail);

    private async Task RunAsync(CancellationToken ct)
    {
        Report(ScreenCastState.Starting);
        var last = ScreenCastState.Starting;
        while (!ct.IsCancellationRequested)
        {
            ScreenCastState state;
            string? detail = null;
            try
            {
                var devices = await Usbmux.ListDevicesAsync(ct).ConfigureAwait(false);
                var device = devices.FirstOrDefault(d => d.ConnectionType == "USB" && _udid != null && Usbmux.SameUdid(d.Udid, _udid))
                             ?? devices.FirstOrDefault(d => d.ConnectionType == "USB");
                if (device == null)
                {
                    state = ScreenCastState.NoDevice;
                }
                else
                {
                    using var tcp = await Usbmux.ConnectAsync(device.Id, DevicePort, ct).ConfigureAwait(false);
                    var stream = tcp.GetStream();
                    var magic = new byte[Magic.Length];
                    await stream.ReadExactlyAsync(magic, ct).ConfigureAwait(false);
                    if (magic.AsSpan().SequenceEqual(Busy)) throw new ScreenCastBusyException();
                    if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Not a ScreenCast stream.");

                    Report(last = ScreenCastState.Streaming);
                    var header = new byte[4];
                    while (!ct.IsCancellationRequested)
                    {
                        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
                        var length = BinaryPrimitives.ReadInt32BigEndian(header);
                        if (length <= 0 || length > MaxFrameBytes) throw new InvalidDataException("Bad frame size.");
                        var frame = new byte[length];
                        await stream.ReadExactlyAsync(frame, ct).ConfigureAwait(false);
                        FrameReceived?.Invoke(frame);
                    }
                    break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ScreenCastBusyException)
            {
                state = ScreenCastState.Busy;
            }
            catch (UsbmuxException ex) when (ex.ConnectionRefused)
            {
                state = ScreenCastState.WaitingForBroadcast;
            }
            catch (System.Net.Sockets.SocketException) when (last != ScreenCastState.Streaming)
            {
                state = ScreenCastState.NoService;
            }
            catch (EndOfStreamException)
            {
                state = ScreenCastState.WaitingForBroadcast; // the broadcast stopped
            }
            catch (Exception ex)
            {
                state = ScreenCastState.WaitingForBroadcast;
                detail = ex.Message;
            }

            if (state != last || detail != null) Report(last = state, detail);
            try { await Task.Delay(TimeSpan.FromSeconds(1.5), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        Report(ScreenCastState.Stopped);
    }

    private sealed class ScreenCastBusyException : Exception;
}
