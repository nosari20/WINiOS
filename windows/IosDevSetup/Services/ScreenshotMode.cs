using System.Text.RegularExpressions;
using IosDevSetup.Models;

namespace IosDevSetup.Services;

/// <summary>
/// With IOSDEVSETUP_SCREENSHOTS=1, the window shows placeholders instead of your Apple ID, team ID, device
/// name, device ID and Windows user folder, so screenshots can be shared (README, bug reports). Only
/// what is shown changes: commands still use the real values.
/// </summary>
public static partial class ScreenshotMode
{
    public static bool On { get; } = Environment.GetEnvironmentVariable("IOSDEVSETUP_SCREENSHOTS") == "1";

    public const string AppleId = "you@example.com";
    public const string Team = "ABCDE12345";
    public const string Udid = "00000000-0000000000000000";
    private const string UserFolder = @"C:\Users\you";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Secrets = new(StringComparer.OrdinalIgnoreCase);

    static ScreenshotMode()
    {
        if (!On) return;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(profile, UserFolder);
        if (profile.Length > 3 && profile[1] == ':')
            Add("/mnt/" + char.ToLowerInvariant(profile[0]) + profile[2..].Replace('\\', '/'), "/mnt/c/Users/you");
        Add(Environment.UserName, "you");
    }

    private static void Add(string? secret, string placeholder)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 3) return;
        lock (Gate) Secrets[secret] = placeholder;
    }

    /// <summary>Replaces the personal values seen so far in a text shown on screen.</summary>
    public static string Text(string text)
    {
        if (!On || string.IsNullOrEmpty(text)) return text;
        KeyValuePair<string, string>[] secrets;
        lock (Gate) secrets = [.. Secrets.OrderByDescending(kv => kv.Key.Length)];  // whole paths before user names
        foreach (var (secret, placeholder) in secrets)
            text = text.Replace(secret, placeholder, StringComparison.OrdinalIgnoreCase);
        return EmailRegex().Replace(text, AppleId);
    }

    /// <summary>Learns the personal values in a fresh status and replaces those that are only shown
    /// (Apple ID, team, device name). The device ID, .xip path and Windows device ID are used by commands:
    /// they stay, and pages pass them through <see cref="Text"/> when they show them.</summary>
    public static void Scrub(EnvStatus s)
    {
        if (!On) return;
        Add(s.AuthField("Apple ID"), AppleId);
        Add(s.AuthField("Team ID"), Team);
        Add(s.DeviceUdid, Udid);
        if (s.DeviceName is { } name)
            Add(name, s.DeviceModel?.StartsWith("iPad", StringComparison.OrdinalIgnoreCase) == true ? "iPad" : "iPhone");
        s.Auth = Opt(s.Auth);
        s.AuthDetail = Opt(s.AuthDetail);
        s.DeviceName = Opt(s.DeviceName);
        s.DeviceError = Opt(s.DeviceError);
        s.DeviceDescription = Opt(s.DeviceDescription);
        s.WslUser = Opt(s.WslUser);
    }

    private static string? Opt(string? text) => text == null ? null : Text(text);

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();
}
