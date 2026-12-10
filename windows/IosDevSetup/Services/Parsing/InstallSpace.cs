using System.Globalization;

namespace IosDevSetup.Services;

/// <summary>
/// Room for the installs: the build tools and the iOS SDK go into Ubuntu's disk, a file on a Windows drive
/// that grows as it fills, so the free space that matters is that drive's.
/// </summary>
public static class InstallSpace
{
    /// <summary>Build tools: Swift (3.6 GB measured), pymobiledevice3, xtool and packages, with room to spare.</summary>
    public const long ToolchainBytes = 6L << 30;

    /// <summary>iOS SDK: 7 GB once installed (measured), more while the .xip is extracted.</summary>
    public const long SdkBytes = 15L << 30;

    /// <summary>Null when there is room; otherwise what to tell the user.</summary>
    public static string? Problem(string what, long needed, long free, string drive) =>
        free >= needed ? null
            : $"{what} needs about {Size(needed)} free on {drive} (where Ubuntu's disk is), and {Size(free)} is free.";

    /// <summary>The drive of the distro's folder ("C:\"), or null when unknown.</summary>
    public static string? DriveOf(string? basePath)
    {
        if (string.IsNullOrEmpty(basePath)) return null;
        if (basePath.StartsWith(@"\\?\", StringComparison.Ordinal)) basePath = basePath[4..];
        return basePath.Length >= 3 && char.IsAsciiLetter(basePath[0]) && basePath[1] == ':' && basePath[2] == '\\'
            ? char.ToUpperInvariant(basePath[0]) + @":\" : null;
    }

    private static string Size(long bytes) =>
        (bytes / (double)(1L << 30)).ToString(bytes % (1L << 30) == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " GB";
}
