using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IosDevSetup.Services;

public sealed class UsbmuxException(int code) : Exception(code switch
{
    2 => "The device is no longer connected.",
    3 => "Nothing is listening on that port of the device.",
    _ => $"Apple Mobile Device Service refused the request (code {code}).",
})
{
    public int Code { get; } = code;
    public bool ConnectionRefused => Code == 3;
}

/// <summary>
/// A minimal client for the usbmux protocol of Apple Mobile Device Service (127.0.0.1:27015):
/// lists devices and opens a TCP connection to a port on a device over USB, like iproxy.
/// Messages: a 16-byte little-endian header (length, version 1, type 8 = plist, tag) and an XML plist.
/// </summary>
public static class Usbmux
{
    public sealed record Device(int Id, string Udid, string ConnectionType);

    public static async Task<IReadOnlyList<Device>> ListDevicesAsync(CancellationToken ct)
    {
        using var tcp = await OpenAsync(ct).ConfigureAwait(false);
        var stream = tcp.GetStream();
        await SendAsync(stream, Message("ListDevices"), ct).ConfigureAwait(false);
        var reply = await ReceiveAsync(stream, ct).ConfigureAwait(false);

        var devices = new List<Device>();
        if (reply.TryGetValue("DeviceList", out var list))
        {
            foreach (var entry in list.Elements("dict").Select(ReadDict))
            {
                if (!entry.TryGetValue("DeviceID", out var id) || !entry.TryGetValue("Properties", out var props)) continue;
                var p = ReadDict(props);
                devices.Add(new Device(
                    (int)long.Parse(id.Value),
                    p.TryGetValue("SerialNumber", out var serial) ? serial.Value : "",
                    p.TryGetValue("ConnectionType", out var type) ? type.Value : ""));
            }
        }
        return devices;
    }

    /// <summary>Opens a connection to <paramref name="port"/> on the device. The returned client's
    /// stream then carries the raw TCP data. Throws <see cref="UsbmuxException"/> on refusal.</summary>
    public static async Task<TcpClient> ConnectAsync(int deviceId, ushort port, CancellationToken ct)
    {
        var tcp = await OpenAsync(ct).ConfigureAwait(false);
        try
        {
            var stream = tcp.GetStream();
            var networkOrderPort = (ushort)((port << 8) | (port >> 8)); // usbmux wants it byte-swapped
            await SendAsync(stream, Message("Connect", ("DeviceID", deviceId), ("PortNumber", networkOrderPort)), ct)
                .ConfigureAwait(false);
            var reply = await ReceiveAsync(stream, ct).ConfigureAwait(false);
            var code = reply.TryGetValue("Number", out var n) ? int.Parse(n.Value) : -1;
            if (code != 0) throw new UsbmuxException(code);
            return tcp;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>Same device, with or without the dash some tools put in UDIDs.</summary>
    public static bool SameUdid(string a, string b) =>
        string.Equals(a.Replace("-", ""), b.Replace("-", ""), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ wire format
    private static async Task<TcpClient> OpenAsync(CancellationToken ct)
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(IPAddress.Loopback, UsbmuxBridge.ServicePort, ct).ConfigureAwait(false);
            return tcp;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    private static string Message(string type, params (string Key, int Value)[] integers)
    {
        var sb = new StringBuilder()
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n")
            .Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n")
            .Append("<plist version=\"1.0\">\n<dict>\n");
        void String(string key, string value) =>
            sb.Append("\t<key>").Append(key).Append("</key>\n\t<string>").Append(SecurityElement.Escape(value)).Append("</string>\n");
        String("MessageType", type);
        String("ClientVersionString", "iOSDevSetup");
        String("ProgName", "iOSDevSetup");
        sb.Append("\t<key>kLibUSBMuxVersion</key>\n\t<integer>3</integer>\n");
        foreach (var (key, value) in integers)
            sb.Append("\t<key>").Append(key).Append("</key>\n\t<integer>").Append(value).Append("</integer>\n");
        return sb.Append("</dict>\n</plist>\n").ToString();
    }

    private static async Task SendAsync(NetworkStream stream, string plist, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(plist);
        var header = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0), header.Length + payload.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 1); // version
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), 8); // plist message
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), 1); // tag
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, XElement>> ReceiveAsync(NetworkStream stream, CancellationToken ct)
    {
        var header = new byte[16];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 16 || length > 16 << 20) throw new InvalidDataException("Bad usbmux reply.");
        var payload = new byte[length - 16];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);

        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new MemoryStream(payload), settings);
        var root = XDocument.Load(reader).Root?.Element("dict") ?? throw new InvalidDataException("Bad usbmux reply.");
        return ReadDict(root);
    }

    /// <summary>A plist dict: key elements followed by their value elements.</summary>
    private static Dictionary<string, XElement> ReadDict(XElement dict)
    {
        var result = new Dictionary<string, XElement>(StringComparer.Ordinal);
        string? key = null;
        foreach (var element in dict.Elements())
        {
            if (element.Name.LocalName == "key") key = element.Value;
            else if (key != null) { result[key] = element; key = null; }
        }
        return result;
    }
}
