using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services.Screen;

/// <summary>Pure helpers for the device screen's server: who can use it, its password, its command line.</summary>
public static class ScreenSupport
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    // The same prefix the script's tidy() drops: timestamp, host, logger name and level.
    private static readonly Regex LogPrefix = new(@"^[0-9-]+ [0-9:,]+ [^ ]+ [^ ]+\[[0-9]+\] (INFO|WARNING|ERROR) ");

    /// <summary>True for iOS 27 or later (the device's ProductVersion, like "27.0.1").</summary>
    public static bool IosSupports(string? deviceOs)
    {
        var major = (deviceOs ?? "").Split('.')[0];
        return int.TryParse(major, out var n) && n >= 27;
    }

    /// <summary>True when the Screen page shows the live control: iOS 27 or later, and this PC isn't known to lack HEVC.</summary>
    public static bool RemoteMode(string? deviceOs, bool? hevcSupported) => IosSupports(deviceOs) && hevcSupported != false;

    /// <summary>A new 24-character password of letters and digits.</summary>
    public static string NewPassword() => RandomNumberGenerator.GetString(Alphabet, 24);

    /// <summary>The bash command that replaces the shell with the script's screen server.</summary>
    public static string Command(string scriptPath, int port, string password, string? udid)
    {
        var command = $"exec bash {Quote(scriptPath)} screen {port} {Quote(password)}";
        return string.IsNullOrEmpty(udid) ? command : command + " " + Quote(udid);
    }

    /// <summary>The Authorization header value for the server's HTTP basic authentication.</summary>
    public static string AuthHeader(string password) =>
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("screen:" + password));

    /// <summary>A server log line for the Output channel, without the log prefix or the password; null if empty.</summary>
    public static string? CleanLine(string line, string password)
    {
        var text = LogPrefix.Replace(line, "").Trim();
        if (text.Length == 0) return null;
        return password.Length == 0 ? text : text.Replace(password, "•••");
    }

    /// <summary>True for the script's line saying it is mounting the developer disk image.</summary>
    public static bool IsPreparing(string line) => line.Contains("Mounting the developer disk image", StringComparison.Ordinal);

    /// <summary>True for a pymobiledevice3 log line as printed (with its prefix). The script tidies the mount's
    /// output and echoes its own lines without one, so after the mount only serve-web prints these.</summary>
    public static bool IsServerLog(string line) => LogPrefix.IsMatch(line);

    /// <summary>A loopback port that was free a moment ago.</summary>
    public static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    // Same rule as Wsl.Quote (Wsl isn't compiled into the tests).
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
