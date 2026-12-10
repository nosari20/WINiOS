using System.Globalization;

namespace IosDevSetup.Services;

/// <summary>What an .ips report is about.</summary>
public enum CrashKind
{
    /// <summary>A process crashed (bug_type 309, or the old text format 109).</summary>
    AppCrash,
    /// <summary>The system killed processes to free memory (JetsamEvent, bug_type 298).</summary>
    Jetsam,
    /// <summary>A process went over a CPU, disk-write or wakeup limit (…_resource reports).</summary>
    Resource,
    /// <summary>Any other report: low battery, stackshots, updates, unknown types.</summary>
    Other,
}

/// <summary>One frame of a backtrace.</summary>
public sealed class CrashFrame
{
    /// <summary>Position in its backtrace, 0 being the frame that was running.</summary>
    public int Index { get; set; }

    /// <summary>Binary name ("ScreenCast", "libswiftCore.dylib"), "???" when the report doesn't say.</summary>
    public string Image { get; set; } = "???";

    /// <summary>Path of the binary on the device, with Apple's privacy placeholders.</summary>
    public string? ImagePath { get; set; }

    /// <summary>Build UUID of the binary, to check that a local build is the one that crashed.</summary>
    public string? ImageUuid { get; set; }

    /// <summary>Load address of the binary on the device.</summary>
    public ulong ImageBase { get; set; }

    /// <summary>Offset of the instruction from <see cref="ImageBase"/>.</summary>
    public ulong ImageOffset { get; set; }

    /// <summary>Address of the instruction on the device.</summary>
    public ulong Address => ImageBase + ImageOffset;

    /// <summary>Function name, demangled ("ContentView.body.getter"), or null when not symbolicated.</summary>
    public string? Symbol { get; set; }

    /// <summary>Bytes from the start of <see cref="Symbol"/>.</summary>
    public ulong? SymbolOffset { get; set; }

    /// <summary>
    /// Source file: a full path after lldb symbolication (a WSL path for a build made in WSL), or
    /// whatever the report says (often only a file name).
    /// </summary>
    public string? File { get; set; }

    public int? Line { get; set; }
    public int? Column { get; set; }

    /// <summary>True for the app's own code (its executable, extensions and embedded frameworks).</summary>
    public bool IsAppImage { get; set; }

    /// <summary>"ContentView.swift:9", or "" without a source location.</summary>
    public string Location
    {
        get
        {
            if (string.IsNullOrEmpty(File)) return "";
            var name = FileNameOf(File);
            return Line is > 0 ? $"{name}:{Line}" : name;
        }
    }

    /// <summary>The symbol, or "ScreenCast + 0x1234" without one.</summary>
    public string DisplayName => Symbol ?? $"{Image} + 0x{ImageOffset:x}";

    /// <summary>One line, like a frame of Xcode's text crash report.</summary>
    public override string ToString()
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{Index,-3} {Image,-30} 0x{Address:x16} {DisplayName}");
        if (Symbol != null && SymbolOffset is { } offset) text += $" + {offset}";
        var location = Location;
        return location.Length > 0 ? $"{text} ({location})" : text;
    }

    // Works for both / and \ whatever the OS.
    internal static string FileNameOf(string path)
    {
        var i = path.LastIndexOfAny(['/', '\\']);
        return i < 0 ? path : path[(i + 1)..];
    }
}

/// <summary>A crash report (.ips) read by <see cref="CrashReportParser"/>.</summary>
public sealed class CrashReport
{
    /// <summary>The .ips file, when read from disk.</summary>
    public string? FilePath { get; set; }
    public string FileName => FilePath == null ? "" : CrashFrame.FileNameOf(FilePath);

    /// <summary>The header's bug_type: "309" crash, "298" jetsam, "" when missing.</summary>
    public string BugType { get; set; } = "";
    public CrashKind Kind { get; set; } = CrashKind.Other;

    /// <summary>
    /// Process the report is about ("ScreenCast"); "JetsamEvent" for a jetsam report (see
    /// <see cref="KilledProcesses"/>); the report's type ("LowBatteryLog") when it names no process.
    /// </summary>
    public string Process { get; set; } = "";
    public string? BundleId { get; set; }

    /// <summary>"1.0 (3)": version and build.</summary>
    public string? AppVersion { get; set; }

    /// <summary>When it happened (the report's capture time, else the time it was written).</summary>
    public DateTimeOffset? Time { get; set; }

    /// <summary>"iPhone OS 26.1 (23B85)".</summary>
    public string? OsVersion { get; set; }

    /// <summary>Mach exception: "EXC_BREAKPOINT", "EXC_BAD_ACCESS", "EXC_CRASH".</summary>
    public string? ExceptionType { get; set; }

    /// <summary>BSD signal: "SIGTRAP", "SIGSEGV", "SIGABRT".</summary>
    public string? Signal { get; set; }

    /// <summary>
    /// One readable line on why: a Swift fatal error or uncaught exception message, the watchdog or
    /// dyld explanation, the bad address, the killed processes (jetsam) or the limit (resource).
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>Index of the crashed thread in the report, -1 when there is none.</summary>
    public int CrashedThreadIndex { get; set; } = -1;

    /// <summary>Thread name or dispatch queue of the crashed thread ("com.apple.main-thread").</summary>
    public string? CrashedThreadName { get; set; }

    /// <summary>Backtrace of the crashed thread, frame 0 first. Empty when there is none.</summary>
    public IReadOnlyList<CrashFrame> CrashedThread { get; set; } = [];

    /// <summary>Where an uncaught Objective-C/C++ exception was thrown, when the report has it.</summary>
    public IReadOnlyList<CrashFrame>? LastExceptionBacktrace { get; set; }

    /// <summary>Jetsam: the processes the system killed (names).</summary>
    public IReadOnlyList<string> KilledProcesses { get; set; } = [];

    /// <summary>Frames of the app's own code in the crashed thread and the exception backtrace.</summary>
    public IEnumerable<CrashFrame> AppFrames =>
        (LastExceptionBacktrace ?? []).Concat(CrashedThread).Where(f => f.IsAppImage);

    /// <summary>
    /// The frame to show first: the app's own frame closest to the crash (in the exception
    /// backtrace when there is one), else the first symbolicated frame of the crashed thread.
    /// </summary>
    public CrashFrame? KeyFrame =>
        AppFrames.FirstOrDefault()
        ?? CrashedThread.FirstOrDefault(f => f.Symbol != null)
        ?? CrashedThread.FirstOrDefault();

    /// <summary>
    /// One line for a list: "ScreenCast: EXC_BREAKPOINT (SIGTRAP) in ContentView.body.getter",
    /// "JetsamEvent: killed MyApp (per-process-limit)", "LowBatteryLog (bug type 120)".
    /// </summary>
    public string Summary
    {
        get
        {
            var process = Process.Length > 0 ? Process : "Unknown";
            if (Kind == CrashKind.AppCrash && (ExceptionType != null || Signal != null))
            {
                var text = $"{process}: {ExceptionType ?? Signal}";
                if (ExceptionType != null && Signal != null) text += $" ({Signal})";
                if (KeyFrame is { } frame) text += " in " + frame.DisplayName;
                return text;
            }
            if (!string.IsNullOrEmpty(Reason)) return $"{process}: {Reason}";
            return BugType.Length > 0 ? $"{process} (bug type {BugType})" : process;
        }
    }

    public override string ToString() => Summary;
}
