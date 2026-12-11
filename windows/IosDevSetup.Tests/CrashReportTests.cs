using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class CrashReportTests
{
    // ---- Fixtures ----
    // App crashes follow Apple's "Interpreting the JSON format of a crash report" (bug_type 309).
    // The app is a tiny SwiftUI test app built with xtool: Button("Crash") { crash(at: 7) } with
    // func crash(at index: Int) { let value = items[index] } on lines 16-17 of ContentView.swift.
    // Its UUID and offsets are the real ones of that debug build, so the lldb output further down
    // is what lldb 21 printed for this report. Identifiers are zeroed, the system images' UUIDs
    // are made up. System reports come from an iPad, cut down to the fields that matter.

    internal const string SwiftFatalError = """
        {"app_name":"CrashDemo","timestamp":"2026-12-10 08:57:01.00 +0100","app_version":"1.0","slice_uuid":"4c4c44fc-5555-3144-a157-0067f10af0e1","adam_id":"0","build_version":"1","platform":2,"bundleID":"com.example.CrashDemo","share_with_app_devs":0,"is_first_party":0,"bug_type":"309","os_version":"iPhone OS 27.0.1 (24A446)","roots_installed":0,"name":"CrashDemo","incident_id":"00000000-0000-4000-8000-000000000000"}
        {
          "uptime" : 2400,
          "procRole" : "Foreground",
          "version" : 2,
          "userID" : 501,
          "deployVersion" : 210,
          "modelCode" : "iPad13,1",
          "coalitionID" : 1234,
          "osVersion" : {
            "isEmbedded" : true,
            "train" : "iPhone OS 27.0.1",
            "releaseType" : "User",
            "build" : "24A446"
          },
          "captureTime" : "2026-12-10 08:56:59.4821 +0100",
          "codeSigningMonitor" : 2,
          "incident" : "00000000-0000-4000-8000-000000000000",
          "pid" : 812,
          "cpuType" : "ARM-64",
          "roots_installed" : 0,
          "bug_type" : "309",
          "procLaunch" : "2026-12-10 08:56:41.1032 +0100",
          "procStartAbsTime" : 57602117408,
          "procExitAbsTime" : 57602538120,
          "procName" : "CrashDemo",
          "procPath" : "\/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo",
          "bundleInfo" : {"CFBundleShortVersionString":"1.0","CFBundleVersion":"1","CFBundleIdentifier":"com.example.CrashDemo"},
          "storeInfo" : {"deviceIdentifierForVendor":"00000000-0000-4000-8000-000000000000","thirdParty":true},
          "parentProc" : "launchd",
          "parentPid" : 1,
          "coalitionName" : "com.example.CrashDemo",
          "crashReporterKey" : "0000000000000000000000000000000000000000",
          "isCorpse" : 1,
          "exception" : {"codes":"0x0000000000000001, 0x00000001a3baa0f4","rawCodes":[1,7041884404],"type":"EXC_BREAKPOINT","signal":"SIGTRAP"},
          "termination" : {"flags":0,"code":5,"namespace":"SIGNAL","indicator":"Trace\/BPT trap: 5","byProc":"exc handler","byPid":812},
          "os_fault" : {"process":"CrashDemo"},
          "asi" : {"libswiftCore.dylib":["CrashDemo\/ContentView.swift:17: Fatal error: Index out of range"]},
          "faultingThread" : 0,
          "threads" : [{"triggered":true,"id":40211,"threadState":{"x":[{"value":0},{"value":1}],"flavor":"ARM_THREAD_STATE64","lr":{"value":7041884336},"pc":{"value":7041884404,"matchesCrashFrame":1},"sp":{"value":6094827136}},"queue":"com.apple.main-thread","frames":[{"imageOffset":254196,"symbol":"_assertionFailure(_:_:file:line:flags:)","symbolLocation":244,"imageIndex":1},{"imageOffset":1531488,"symbol":"Array.subscript.getter","symbolLocation":112,"imageIndex":1},{"imageOffset":20948,"imageIndex":0},{"imageOffset":20856,"symbol":"closure #1 in closure #1 in ContentView.body.getter","symbolLocation":44,"imageIndex":0},{"imageOffset":10489996,"symbol":"PrimitiveButtonStyleConfiguration.trigger()","symbolLocation":76,"imageIndex":2},{"imageOffset":2715012,"symbol":"ButtonAction.callAsFunction()","symbolLocation":40,"imageIndex":2},{"imageOffset":20568,"symbol":"start","symbolLocation":6076,"imageIndex":4}]},{"id":40250,"frames":[{"imageOffset":5528,"symbol":"__workq_kernreturn","symbolLocation":8,"imageIndex":3}]},{"id":40251,"name":"com.apple.uikit.eventfetch-thread","frames":[{"imageOffset":3076,"symbol":"mach_msg2_trap","symbolLocation":8,"imageIndex":3}]}],
          "usedImages" : [
          {
            "source" : "P",
            "arch" : "arm64",
            "base" : 4340350976,
            "size" : 114688,
            "uuid" : "4c4c44fc-5555-3144-a157-0067f10af0e1",
            "path" : "\/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo",
            "name" : "CrashDemo"
          },
          {
            "source" : "P",
            "arch" : "arm64e",
            "base" : 7041630208,
            "size" : 3964928,
            "uuid" : "0a1b2c3d-0000-3000-8000-000000000001",
            "path" : "\/usr\/lib\/swift\/libswiftCore.dylib",
            "name" : "libswiftCore.dylib"
          },
          {
            "source" : "P",
            "arch" : "arm64e",
            "base" : 6994132992,
            "size" : 25165824,
            "uuid" : "0a1b2c3d-0000-3000-8000-000000000002",
            "path" : "\/System\/Library\/Frameworks\/SwiftUI.framework\/SwiftUI",
            "name" : "SwiftUI"
          },
          {
            "source" : "P",
            "arch" : "arm64e",
            "base" : 8365801472,
            "size" : 233472,
            "uuid" : "0a1b2c3d-0000-3000-8000-000000000003",
            "path" : "\/usr\/lib\/system\/libsystem_kernel.dylib",
            "name" : "libsystem_kernel.dylib"
          },
          {
            "source" : "P",
            "arch" : "arm64e",
            "base" : 7661076480,
            "size" : 540672,
            "uuid" : "0a1b2c3d-0000-3000-8000-000000000004",
            "path" : "\/usr\/lib\/dyld",
            "name" : "dyld"
          },
          {
            "size" : 0,
            "source" : "A",
            "base" : 0,
            "uuid" : "00000000-0000-0000-0000-000000000000"
          }
        ],
          "sharedCache" : {"base":6874873856,"size":5049925632,"uuid":"0a1b2c3d-0000-3000-8000-0000000000ff"},
          "vmSummary" : "ReadOnly portion of Libraries: Total=1.2G resident=0K(0%)",
          "legacyInfo" : {"threadTriggered":{"queue":"com.apple.main-thread"}},
          "logWritingSignature" : "0000000000000000000000000000000000000000",
          "trialInfo" : {"rollouts":[],"experiments":[]}
        }
        """;

    // An uncaught Objective-C exception: abort() on the main thread, the throw site in lastExceptionBacktrace.
    internal const string UncaughtException = """
        {"app_name":"CrashDemo","timestamp":"2026-12-10 09:12:40.00 +0100","app_version":"1.0","build_version":"1","bundleID":"com.example.CrashDemo","bug_type":"309","os_version":"iPhone OS 27.0.1 (24A446)","name":"CrashDemo","incident_id":"00000000-0000-4000-8000-000000000000"}
        {
          "procName" : "CrashDemo",
          "procPath" : "\/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo",
          "captureTime" : "2026-12-10 09:12:39.1200 +0100",
          "exception" : {"codes":"0x0000000000000000, 0x0000000000000000","rawCodes":[0,0],"type":"EXC_CRASH","signal":"SIGABRT"},
          "termination" : {"flags":0,"code":6,"namespace":"SIGNAL","indicator":"Abort trap: 6","byProc":"CrashDemo","byPid":812},
          "asi" : {"libsystem_c.dylib":["abort() called"],"CoreFoundation":["*** Terminating app due to uncaught exception 'NSInvalidArgumentException', reason: '-[__NSCFNumber length]: unrecognized selector sent to instance 0x8000000000000000'","terminating with uncaught exception of type NSException"]},
          "lastExceptionBacktrace" : [{"imageOffset":972148,"symbol":"__exceptionPreprocess","symbolLocation":164,"imageIndex":2},{"imageOffset":178712,"symbol":"objc_exception_throw","symbolLocation":88,"imageIndex":3},{"imageOffset":20948,"symbol":"ContentView.crash(at:)","symbolLocation":76,"imageIndex":0},{"imageOffset":20856,"symbol":"closure #1 in closure #1 in ContentView.body.getter","symbolLocation":44,"imageIndex":0}],
          "faultingThread" : 0,
          "threads" : [{"triggered":true,"id":40211,"queue":"com.apple.main-thread","frames":[{"imageOffset":38464,"symbol":"__pthread_kill","symbolLocation":8,"imageIndex":1},{"imageOffset":467260,"symbol":"abort","symbolLocation":124,"imageIndex":1}]}],
          "usedImages" : [
            {"source":"P","arch":"arm64","base":4340350976,"size":114688,"uuid":"4c4c44fc-5555-3144-a157-0067f10af0e1","path":"\/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo","name":"CrashDemo"},
            {"source":"P","arch":"arm64e","base":8365801472,"size":233472,"uuid":"0a1b2c3d-0000-3000-8000-000000000003","path":"\/usr\/lib\/system\/libsystem_kernel.dylib","name":"libsystem_kernel.dylib"},
            {"source":"P","arch":"arm64e","base":6945828864,"size":5521408,"uuid":"0a1b2c3d-0000-3000-8000-000000000005","path":"\/System\/Library\/Frameworks\/CoreFoundation.framework\/CoreFoundation","name":"CoreFoundation"},
            {"source":"P","arch":"arm64e","base":6869745664,"size":290816,"uuid":"0a1b2c3d-0000-3000-8000-000000000006","path":"\/usr\/lib\/libobjc.A.dylib","name":"libobjc.A.dylib"}
          ]
        }
        """;

    // A null pointer read in the app's own code, on a background thread; no faultingThread key.
    private const string BadAccess = """
        {"app_name":"CrashDemo","timestamp":"2026-12-10 09:30:00.00 +0100","bug_type":"309","name":"CrashDemo"}
        {
          "procName" : "CrashDemo",
          "exception" : {"codes":"0x0000000000000001, 0x0000000000000010","type":"EXC_BAD_ACCESS","signal":"SIGSEGV","subtype":"KERN_INVALID_ADDRESS at 0x0000000000000010"},
          "termination" : {"code":11,"namespace":"SIGNAL","indicator":"Segmentation fault: 11","byProc":"exc handler"},
          "threads" : [{"id":1,"queue":"com.apple.main-thread","frames":[]},{"triggered":true,"id":2,"name":"Worker","frames":[{"imageOffset":20912,"imageIndex":0},{"imageOffset":20856,"imageIndex":0}]}],
          "usedImages" : [{"source":"P","arch":"arm64","base":4340350976,"size":114688,"uuid":"4c4c44fc-5555-3144-a157-0067f10af0e1","path":"\/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo","name":"CrashDemo"}]
        }
        """;

    private const string Watchdog = """
        {"app_name":"CrashDemo","timestamp":"2026-12-10 09:40:00.00 +0100","bug_type":"309","name":"CrashDemo"}
        {
          "procName" : "CrashDemo",
          "exception" : {"codes":"0x0000000000000000, 0x0000000000000000","type":"EXC_CRASH","signal":"SIGKILL"},
          "termination" : {"code":2343432205,"flags":6,"namespace":"FRONTBOARD","reasons":["<RBSTerminateContext| domain:10 code:0x8BADF00D explanation:scene-update watchdog transgression: app<com.example.CrashDemo(00000000-0000-4000-8000-000000000000)>:812 exhausted real (wall clock) time allowance of 10.00 seconds\nProcessVisibility: Foreground\nProcessState: Running"]},
          "faultingThread" : 0,
          "threads" : [{"triggered":true,"frames":[]}]
        }
        """;

    private const string MissingLibrary = """
        {"app_name":"CrashDemo","timestamp":"2026-12-10 09:50:00.00 +0100","bug_type":"309","name":"CrashDemo"}
        {
          "procName" : "CrashDemo",
          "exception" : {"codes":"0x0000000000000000, 0x0000000000000000","type":"EXC_CRASH","signal":"SIGABRT"},
          "termination" : {"code":1,"flags":518,"namespace":"DYLD","indicator":"Library missing","details":["(terminated at launch; ignore backtrace)"],"reasons":["Library not loaded: @rpath\/Helper.framework\/Helper","Referenced from: <4C4C44FC-5555-3144-A157-0067F10AF0E1> \/private\/var\/containers\/Bundle\/Application\/00000000-0000-4000-8000-000000000000\/CrashDemo.app\/CrashDemo","Reason: tried: '\/usr\/lib\/swift\/Helper.framework\/Helper' (no such file)"]},
          "asi" : {"dyld":["dyld4 config: DYLD_LIBRARY_PATH=\/usr\/lib\/system\/introspection"]},
          "faultingThread" : 0,
          "threads" : [{"triggered":true,"frames":[]}]
        }
        """;

    internal const string Jetsam = """
        {"bug_type":"298","timestamp":"2026-11-28 18:25:32.00 +0100","os_version":"iPhone OS 27.0.1 (24A446)","roots_installed":0,"incident_id":"00000000-0000-4000-8000-000000000000"}
        {
          "build" : "iPhone OS 27.0.1 (24A446)",
          "product" : "iPad13,1",
          "date" : "2026-11-28 18:25:32.35 +0100",
          "bug_type" : "298",
          "timeDelta" : 21,
          "memoryStatus" : {"compressorSize":19569,"pageSize":16384},
          "largestProcess" : "CrashDemo",
          "genCounter" : 1,
          "processes" : [
          {"states":["frontmost","resume"],"rpages":91240,"name":"CrashDemo","priority":100,"reason":"per-process-limit","pid":812,"lifetimeMax":91240},
          {"states":["daemon","idle"],"rpages":1526,"name":"mediaserverd","priority":0,"pid":98},
          {"states":["daemon","idle"],"rpages":152,"name":"contactsdonationagent","priority":0,"reason":"highwater","pid":565}
          ]
        }
        """;

    private const string CpuResource = """
        {"duration_ms":"97909","share_with_app_devs":0,"roots_installed":0,"bug_type":"202","os_version":"iPhone OS 27.0.1 (24A446)","slice_uuid":"00000000-0000-4000-8000-000000000000","is_first_party":1,"incident_id":"00000000-0000-4000-8000-000000000000","timestamp":"2026-11-22 15:02:41.00 +0100","app_name":"PerfPowerServices","name":"PerfPowerServices"}
        Date/Time:        2026-11-22 15:01:02.159 +0100
        End time:         2026-11-22 15:02:40.068 +0100
        OS Version:       iPhone OS 27.0.1 (Build 24A446)
        Architecture:     arm64e
        Report Version:   73

        Data Source:      Microstackshots

        Command:          PerfPowerServices
        Path:             /usr/libexec/PerfPowerServices
        PID:              501

        Event:            cpu usage
        Action taken:     none
        CPU:              90 seconds cpu time over 98 seconds (92% cpu average), exceeding limit of 50% cpu over 180 seconds
        CPU limit:        90s
        Limit duration:   180s

        Heaviest stack for the target process:
          7  ??? (libsystem_pthread.dylib + 2320) [0x192ba6910]
          7  ??? (libdispatch.dylib + 86244) [0x1c11720e4]
        """;

    // Header, a JSON line, then text: the body is not one JSON document.
    private const string LowBattery = """
        {"bug_type":"120","timestamp":"2026-11-17 09:05:45.00 +0100","os_version":"iPhone OS 27.0.1 (24A446)","roots_installed":0}
        {"bug_type":"120","os_version":"iPhone OS 27.0.1 (24A446)"}
        Incident Identifier: 00000000-0000-4000-8000-000000000000
        Date:                2026-11-17 09:05:45.026 +0100
        OS Version:          iPhone OS 27.0.1 (24A446)

        Screen Brightness: 1.000000
        Capacity: 1
        Voltage: 3671 mV
        """;

    private const string Stackshot = """
        {"bug_type":"288","timestamp":"2026-11-22 14:43:13.00 +0100","os_version":"iPhone OS 27.0.1 (24A446)","roots_installed":0}
        {
          "build" : "iPhone OS 27.0.1 (24A446)",
          "product" : "iPad13,1",
          "reason" : "Potential CM database inconsistency, time jump",
          "exception" : "0xd1510c8d",
          "bug_type" : "288",
          "date" : "2026-11-22 14:43:11.55 +0100"
        }
        """;

    private static CrashReport ParseSwiftCrash() => CrashReportParser.Parse(SwiftFatalError, "CrashDemo");

    // ---- App crashes ----

    [Fact]
    public void Swift_fatal_error_header_and_exception()
    {
        var report = ParseSwiftCrash();

        Assert.Equal("309", report.BugType);
        Assert.Equal(CrashKind.AppCrash, report.Kind);
        Assert.Equal("CrashDemo", report.Process);
        Assert.Equal("com.example.CrashDemo", report.BundleId);
        Assert.Equal("1.0 (1)", report.AppVersion);
        Assert.Equal("iPhone OS 27.0.1 (24A446)", report.OsVersion);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 56, 59, TimeSpan.FromHours(1)).AddTicks(4821000), report.Time);
        Assert.Equal("EXC_BREAKPOINT", report.ExceptionType);
        Assert.Equal("SIGTRAP", report.Signal);
        Assert.Equal("CrashDemo/ContentView.swift:17: Fatal error: Index out of range", report.Reason);
    }

    [Fact]
    public void Swift_fatal_error_crashed_thread()
    {
        var report = ParseSwiftCrash();

        Assert.Equal(0, report.CrashedThreadIndex);
        Assert.Equal("com.apple.main-thread", report.CrashedThreadName);
        Assert.Null(report.LastExceptionBacktrace);
        Assert.Equal(7, report.CrashedThread.Count);

        var top = report.CrashedThread[0];
        Assert.Equal(0, top.Index);
        Assert.Equal("libswiftCore.dylib", top.Image);
        Assert.Equal("_assertionFailure(_:_:file:line:flags:)", top.Symbol);
        Assert.Equal(244UL, top.SymbolOffset);
        Assert.Equal(0x1a3baa0f4UL, top.Address); // the pc in the exception codes
        Assert.False(top.IsAppImage);

        var app = report.CrashedThread[2];
        Assert.Equal("CrashDemo", app.Image);
        Assert.Equal(0x102b48000UL, app.ImageBase);
        Assert.Equal(20948UL, app.ImageOffset);
        Assert.Equal(0x102b4d1d4UL, app.Address);
        Assert.Equal("4c4c44fc-5555-3144-a157-0067f10af0e1", app.ImageUuid);
        Assert.Null(app.Symbol);
        Assert.True(app.IsAppImage);

        Assert.Equal(new[] { 2, 3 }, report.AppFrames.Select(f => f.Index));
    }

    [Fact]
    public void Summary_names_the_first_app_frame()
    {
        var report = ParseSwiftCrash();
        // Frame 2 has no symbol yet: it shows as image + offset.
        Assert.Equal("CrashDemo: EXC_BREAKPOINT (SIGTRAP) in CrashDemo + 0x51d4", report.Summary);

        report.CrashedThread[2].Symbol = "ContentView.crash(at:)";
        Assert.Equal("CrashDemo: EXC_BREAKPOINT (SIGTRAP) in ContentView.crash(at:)", report.Summary);
    }

    [Fact]
    public void App_frames_are_found_from_the_path_without_an_app_name()
    {
        var report = CrashReportParser.Parse(SwiftFatalError);
        Assert.Equal(new[] { 2, 3 }, report.AppFrames.Select(f => f.Index));
    }

    [Fact]
    public void App_name_also_marks_extensions_and_frameworks_inside_the_app()
    {
        var text = SwiftFatalError
            .Replace("\"name\" : \"SwiftUI\"", "\"name\" : \"Helper\"")
            .Replace("\\/System\\/Library\\/Frameworks\\/SwiftUI.framework\\/SwiftUI",
                "\\/private\\/var\\/containers\\/Bundle\\/Application\\/00000000-0000-4000-8000-000000000000\\/CrashDemo.app\\/Frameworks\\/Helper.framework\\/Helper");
        var report = CrashReportParser.Parse(text, "CrashDemo");

        Assert.Equal(new[] { 2, 3, 4, 5 }, report.AppFrames.Select(f => f.Index));
        Assert.Equal("Helper", report.CrashedThread[4].Image);
    }

    [Fact]
    public void System_apps_are_not_app_code_without_an_app_name()
    {
        var text = SwiftFatalError.Replace(
            "\\/private\\/var\\/containers\\/Bundle\\/Application\\/00000000-0000-4000-8000-000000000000\\/CrashDemo.app\\/CrashDemo",
            "\\/Applications\\/MobileSafari.app\\/MobileSafari");
        Assert.Empty(CrashReportParser.Parse(text).AppFrames);
    }

    [Fact]
    public void Uncaught_exception_gives_its_reason_and_backtrace()
    {
        var report = CrashReportParser.Parse(UncaughtException, "CrashDemo");

        Assert.Equal("EXC_CRASH", report.ExceptionType);
        Assert.Equal("SIGABRT", report.Signal);
        Assert.Equal("*** Terminating app due to uncaught exception 'NSInvalidArgumentException', reason: "
            + "'-[__NSCFNumber length]: unrecognized selector sent to instance 0x8000000000000000'", report.Reason);
        Assert.Equal(2, report.CrashedThread.Count);
        Assert.Equal("__pthread_kill", report.CrashedThread[0].Symbol);

        var backtrace = Assert.IsAssignableFrom<IReadOnlyList<CrashFrame>>(report.LastExceptionBacktrace);
        Assert.Equal(4, backtrace.Count);
        Assert.Equal("CoreFoundation", backtrace[0].Image);
        Assert.Equal("__exceptionPreprocess", backtrace[0].Symbol);
        Assert.True(backtrace[2].IsAppImage);
        // The throw site, not abort(), is what the list shows.
        Assert.Same(backtrace[2], report.KeyFrame);
        Assert.Equal("CrashDemo: EXC_CRASH (SIGABRT) in ContentView.crash(at:)", report.Summary);
    }

    [Fact]
    public void Bad_access_uses_the_triggered_thread_and_the_subtype()
    {
        var report = CrashReportParser.Parse(BadAccess);

        Assert.Equal(1, report.CrashedThreadIndex);
        Assert.Equal("Worker", report.CrashedThreadName);
        Assert.Equal("KERN_INVALID_ADDRESS at 0x0000000000000010", report.Reason);
        Assert.Equal("CrashDemo: EXC_BAD_ACCESS (SIGSEGV) in CrashDemo + 0x51b0", report.Summary);
        Assert.Equal("0   CrashDemo                      0x0000000102b4d1b0 CrashDemo + 0x51b0", report.CrashedThread[0].ToString());
    }

    [Fact]
    public void Watchdog_gives_the_explanation()
    {
        var report = CrashReportParser.Parse(Watchdog);
        Assert.Equal("scene-update watchdog transgression: app<com.example.CrashDemo(00000000-0000-4000-8000-000000000000)>:812 "
            + "exhausted real (wall clock) time allowance of 10.00 seconds", report.Reason);
        Assert.Empty(report.CrashedThread);
        Assert.Equal("CrashDemo: EXC_CRASH (SIGKILL)", report.Summary);
    }

    [Fact]
    public void Missing_library_gives_the_dyld_reason_not_its_config()
    {
        var report = CrashReportParser.Parse(MissingLibrary);
        Assert.Equal("Library not loaded: @rpath/Helper.framework/Helper", report.Reason);
    }

    [Fact]
    public void Signal_indicator_is_the_last_resort()
    {
        var text = SwiftFatalError.Replace(
            "\"asi\" : {\"libswiftCore.dylib\":[\"CrashDemo\\/ContentView.swift:17: Fatal error: Index out of range\"]},", "");
        Assert.Equal("Trace/BPT trap: 5", CrashReportParser.Parse(text).Reason);
    }

    [Fact]
    public void Text_crash_format()
    {
        const string text = """
            {"bug_type":"109","timestamp":"2020-05-04 10:00:00.00 +0200","app_name":"OldApp","name":"OldApp"}
            Incident Identifier: 00000000-0000-4000-8000-000000000000
            Process:               OldApp [1234]
            Identifier:            com.example.OldApp
            Version:               2.1 (7)
            Exception Type:  EXC_CRASH (SIGABRT)
            Termination Reason: Namespace SIGNAL, Code 0x6
            """;
        var report = CrashReportParser.Parse(text);

        Assert.Equal(CrashKind.AppCrash, report.Kind);
        Assert.Equal("OldApp", report.Process);
        Assert.Equal("com.example.OldApp", report.BundleId);
        Assert.Equal("2.1 (7)", report.AppVersion);
        Assert.Equal("EXC_CRASH", report.ExceptionType);
        Assert.Equal("SIGABRT", report.Signal);
        Assert.Equal("Namespace SIGNAL, Code 0x6", report.Reason);
    }

    // ---- System reports ----

    [Fact]
    public void Jetsam_lists_the_killed_processes()
    {
        var report = CrashReportParser.Parse(Jetsam);

        Assert.Equal(CrashKind.Jetsam, report.Kind);
        Assert.Equal("298", report.BugType);
        Assert.Equal("JetsamEvent", report.Process);
        Assert.Equal(new[] { "CrashDemo", "contactsdonationagent" }, report.KilledProcesses);
        Assert.Equal("killed CrashDemo (per-process-limit), contactsdonationagent (highwater); largest process CrashDemo", report.Reason);
        Assert.Equal("JetsamEvent: " + report.Reason, report.Summary);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 18, 25, 32, 350, TimeSpan.FromHours(1)), report.Time);
        Assert.Empty(report.CrashedThread);
        Assert.Equal(-1, report.CrashedThreadIndex);
    }

    [Fact]
    public void Resource_report_gives_the_limit()
    {
        var report = CrashReportParser.Parse(CpuResource);

        Assert.Equal(CrashKind.Resource, report.Kind);
        Assert.Equal("PerfPowerServices", report.Process);
        Assert.Equal("cpu usage, 90 seconds cpu time over 98 seconds (92% cpu average), exceeding limit of 50% cpu over 180 seconds", report.Reason);
        Assert.Equal("PerfPowerServices: " + report.Reason, report.Summary);
        Assert.Equal(new DateTimeOffset(2026, 11, 22, 15, 2, 41, TimeSpan.FromHours(1)), report.Time);
    }

    [Fact]
    public void Low_battery_log_is_other_with_its_header()
    {
        var report = CrashReportParser.Parse(LowBattery);

        Assert.Equal(CrashKind.Other, report.Kind);
        Assert.Equal("120", report.BugType);
        Assert.Equal("LowBatteryLog", report.Process);
        Assert.Equal("iPhone OS 27.0.1 (24A446)", report.OsVersion);
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 9, 5, 45, TimeSpan.FromHours(1)), report.Time);
        Assert.Null(report.Reason);
        Assert.Equal("LowBatteryLog (bug type 120)", report.Summary);
    }

    [Fact]
    public void Stackshot_keeps_its_reason()
    {
        var report = CrashReportParser.Parse(Stackshot);
        Assert.Equal(CrashKind.Other, report.Kind);
        Assert.Equal("Stackshot: Potential CM database inconsistency, time jump", report.Summary);
        Assert.Equal(new DateTimeOffset(2026, 11, 22, 14, 43, 11, 550, TimeSpan.FromHours(1)), report.Time);
    }

    [Fact]
    public void Unknown_type_keeps_the_header()
    {
        const string text = """
            {"bug_type":"999","timestamp":"2026-12-01 10:00:00.00 +0100","os_version":"iPhone OS 27.0.1 (24A446)","name":"somethingd"}
            {"whatever":[1,2,3],"nested":{"a":null}}
            """;
        var report = CrashReportParser.Parse(text);

        Assert.Equal(CrashKind.Other, report.Kind);
        Assert.Equal("somethingd", report.Process);
        Assert.Equal("somethingd (bug type 999)", report.Summary);
        Assert.Equal("iPhone OS 27.0.1 (24A446)", report.OsVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a report")]
    [InlineData("{\"bug_type\":\"309\",\"name\":\"CrashDemo\"}")]
    [InlineData("{\"bug_type\":\"309\",\"name\":\"CrashDemo\"}\n{\"procName\":\"CrashDemo\",\"threads\":[{\"frames\":[{\"imageIndex\":")]
    [InlineData("{\"bug_type\":309}\n{\"faultingThread\":7,\"threads\":\"no\",\"usedImages\":{},\"exception\":[],\"asi\":5}")]
    [InlineData("{\"bug_type\":\"309\"}\n{\"threads\":[{\"triggered\":true,\"frames\":[{\"imageIndex\":99,\"imageOffset\":-5},7,{\"imageIndex\":\"x\"}]}],\"usedImages\":[3]}")]
    public void Damaged_reports_do_not_throw(string text)
    {
        var report = CrashReportParser.Parse(text);
        Assert.NotNull(report.Summary);
        Assert.NotEqual("", report.Process);
    }

    [Fact]
    public void Byte_order_mark_and_windows_line_ends_are_fine()
    {
        var report = CrashReportParser.Parse((char)0xFEFF + Jetsam.ReplaceLineEndings("\r\n"));
        Assert.Equal(CrashKind.Jetsam, report.Kind);
        Assert.Equal(2, report.KilledProcesses.Count);
    }

    [Fact]
    public void Truncated_crash_keeps_what_the_header_says()
    {
        var report = CrashReportParser.Parse(SwiftFatalError[..2000], "CrashDemo");
        Assert.Equal(CrashKind.AppCrash, report.Kind);
        Assert.Equal("CrashDemo", report.Process);
        Assert.Equal("com.example.CrashDemo", report.BundleId);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 57, 1, TimeSpan.FromHours(1)), report.Time);
        Assert.Empty(report.CrashedThread);
    }

    [Fact]
    public void Frames_with_bad_image_indexes_are_kept_as_unknown()
    {
        var report = CrashReportParser.Parse("{\"bug_type\":\"309\"}\n{\"threads\":[{\"triggered\":true,\"frames\":"
            + "[{\"imageIndex\":99,\"imageOffset\":16},{\"imageIndex\":0,\"imageOffset\":\"0x20\"}]}],\"usedImages\":[{\"base\":4096,\"name\":\"A\"}]}");

        Assert.Equal(2, report.CrashedThread.Count);
        Assert.Equal("???", report.CrashedThread[0].Image);
        Assert.Equal(16UL, report.CrashedThread[0].Address);
        Assert.Equal("A", report.CrashedThread[1].Image);
        Assert.Equal(4096UL + 0x20, report.CrashedThread[1].Address);
    }

    [Fact]
    public void ParseFile_names_the_report_from_its_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "crash-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "stacks-2026-11-22-144313.ips");
            File.WriteAllText(path, Stackshot);
            var report = CrashReportParser.ParseFile(path);

            Assert.Equal(path, report.FilePath);
            Assert.Equal("stacks-2026-11-22-144313.ips", report.FileName);
            Assert.Equal("stacks", report.Process);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---- Symbolication ----

    private const string Binary = "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo";

    // What lldb 21 (swiftly, WSL Ubuntu) printed for BuildLldbCommand(Binary, AppFrames) on the real
    // debug build of the fixture's app (paths shortened).
    internal const string LldbDebugOutput = """
        (lldb) target create --arch arm64 "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo"
        Current executable set to '/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo' (arm64).
        (lldb) target modules load --uuid 4c4c44fc-5555-3144-a157-0067f10af0e1 --file "CrashDemo" __TEXT 0x102b48000
        section '__TEXT' loaded at 0x102b48000
        (lldb) image lookup --verbose --address 0x102b4d1d3
              Address: CrashDemo[0x00000001000051d3] (CrashDemo.__TEXT.__text + 4563)
              Summary: CrashDemo`CrashDemo.ContentView.crash(at: Swift.Int) -> () + 75 at ContentView.swift:17:26
               Module: file = "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo", arch = "arm64"
          CompileUnit: id = {0x00000000}, file = "/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift", language = "<not loaded>"
             Function: id = {0x4000010000000aa4}, name = "CrashDemo.ContentView.crash(at: Swift.Int) -> ()", mangled = "$s9CrashDemo11ContentViewV5crash2atySi_tF", range = [0x0000000102b4d188-0x0000000102b4d270)
             FuncType: id = {0x4000010000000aa4}, byte-size = 8, decl = ContentView.swift:16, compiler_type = ""
               Blocks: id = {0x4000010000000aa4}, range = [0x102b4d188-0x102b4d270)
            LineEntry: [0x0000000102b4d1b0-0x0000000102b4d1e4): /mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift:17:26
               Symbol: id = {0x00000106}, range = [0x0000000102b4d188-0x0000000102b4d270), name="CrashDemo.ContentView.crash(at: Swift.Int) -> ()", mangled="$s9CrashDemo11ContentViewV5crash2atySi_tF"
             Variable: id = {0x4000010000000ab7}, name = "index", type = "Swift.Int", valid ranges = <block>, location = DW_OP_fbreg -8, decl = ContentView.swift:16
             Variable: id = {0x4000010000000ac5}, name = "self", type = "CrashDemo.ContentView", valid ranges = <block>, location = DW_OP_fbreg -16, DW_OP_deref, decl = ContentView.swift:16

        (lldb) image lookup --verbose --address 0x102b4d177
              Address: CrashDemo[0x0000000100005177] (CrashDemo.__TEXT.__text + 4471)
              Summary: CrashDemo`closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some + 43 at ContentView.swift:10:17
               Module: file = "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo", arch = "arm64"
          CompileUnit: id = {0x00000000}, file = "/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift", language = "swift"
             Function: id = {0x4000010000000a64}, name = "closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some", mangled = "$s9CrashDemo11ContentViewV4bodyQrvg7SwiftUI05TupleD0VyAE4TextV_AE6ButtonVyAIGtGyXEfU_yyScMYccfU_", range = [0x0000000102b4d14c-0x0000000102b4d188)
             FuncType: id = {0x4000010000000a64}, byte-size = 8, decl = ContentView.swift:9, compiler_type = ""
               Blocks: id = {0x4000010000000a64}, range = [0x102b4d14c-0x102b4d188)
            LineEntry: [0x0000000102b4d16c-0x0000000102b4d178): /mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift:10:17
               Symbol: id = {0x0000006f}, range = [0x0000000102b4d14c-0x0000000102b4d188), name="closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some", mangled="$s9CrashDemo11ContentViewV4bodyQrvg7SwiftUI05TupleD0VyAE4TextV_AE6ButtonVyAIGtGyXEfU_yyScMYccfU_"
             Variable: id = {0x4000010000000a7d}, name = "self", type = "CrashDemo.ContentView", valid ranges = <block>, location = DW_OP_breg31 WSP+8, DW_OP_deref, decl = ContentView.swift:6
        """;

    // A release build: crash(at:) and the items getter (a macro expansion) are inlined into the closure.
    private const string LldbInlinedOutput = """
        (lldb) image lookup --verbose --address 0x102b4c770
              Address: CrashDemo[0x0000000100004770] (CrashDemo.__TEXT.__text + 1904)
              Summary: CrashDemo`closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some + 40 [inlined] CrashDemo.ContentView.items.getter : Swift.Array<Swift.Int> + 20 at @__swiftmacro_9CrashDemo11ContentViewV5items33_3B849F16DE8A6EA5EC22F38ED81975EDLL5StatefMa_.swift:3:17
                       CrashDemo`closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some + 20 [inlined] CrashDemo.ContentView.crash(at: Swift.Int) -> () at ContentView.swift:17:26
                       CrashDemo`closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some + 20 at ContentView.swift:10:17
               Module: file = "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo", arch = "arm64"
          CompileUnit: id = {0x00000000}, file = "/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift", language = "<not loaded>"
             Function: id = {0x4000010000000641}, name = "closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some", mangled = "$s9CrashDemo11ContentViewV4bodyQrvg7SwiftUI05TupleD0VyAE4TextV_AE6ButtonVyAIGtGyXEfU_yyScMYccfU_", range = [0x0000000102b4c748-0x0000000102b4c800)
             FuncType: id = {0x4000010000000641}, byte-size = 8, decl = ContentView.swift:9, compiler_type = ""
               Blocks: id = {0x4000010000000641}, range = [0x102b4c748-0x102b4c800)
                       id = {0x4000010000000663}, ranges = [0x102b4c75c-0x102b4c78c)[0x102b4c790-0x102b4c7e4)[0x102b4c7fc-0x102b4c800), name = "crash", decl = ContentView.swift:16, mangled = $s9CrashDemo11ContentViewV5crash2atySi_tF
                       id = {0x400001000000067e}, range = [0x102b4c75c-0x102b4c77c), name = "items.get", decl = @__swiftmacro_9CrashDemo11ContentViewV5items33_3B849F16DE8A6EA5EC22F38ED81975EDLL5StatefMa_.swift:2, mangled = $s9CrashDemo11ContentViewV5items33_3B849F16DE8A6EA5EC22F38ED81975EDLLSaySiGvg
            LineEntry: [0x0000000102b4c75c-0x0000000102b4c77c): /tmp/swift-generated-sources/@__swiftmacro_9CrashDemo11ContentViewV5items33_3B849F16DE8A6EA5EC22F38ED81975EDLL5StatefMa_.swift:3:17
               Symbol: id = {0x0000006e}, range = [0x0000000102b4c748-0x0000000102b4c800), name="closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some", mangled="$s9CrashDemo11ContentViewV4bodyQrvg7SwiftUI05TupleD0VyAE4TextV_AE6ButtonVyAIGtGyXEfU_yyScMYccfU_"
        """;

    private const string LldbWrongBuildOutput = """
        (lldb) target create --arch arm64 "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo"
        Current executable set to '/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo' (arm64).
        (lldb) target modules load --uuid 4c4c44fc-5555-3144-a157-0067f10af0e1 --file "CrashDemo" __TEXT 0x102b48000
        error: no modules were found  that match file=/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo uuid=4C4C44FC-5555-3144-A157-0067F10AF0E1.
        """;

    private const string LldbMissingBinaryOutput = """
        (lldb) target create --arch arm64 "/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo"
        error: '/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo' does not exist
        """;

    [Fact]
    public void App_binary_path_is_xtools_bundle()
    {
        Assert.Equal(Binary, CrashSymbolicator.AppBinaryPath("/mnt/c/Projects/CrashDemo/", "CrashDemo"));
    }

    [Fact]
    public void Lldb_arguments_load_the_image_at_its_device_address()
    {
        var report = ParseSwiftCrash();
        var args = CrashSymbolicator.BuildLldbArguments(Binary, report.CrashedThread);

        Assert.Equal(new[]
        {
            "--batch", "--no-lldbinit",
            "-o", "target create --arch arm64 \"/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo\"",
            "-o", "target modules load --uuid 4c4c44fc-5555-3144-a157-0067f10af0e1 --file \"CrashDemo\" __TEXT 0x102b48000",
            // Return addresses (frames 2 and 3) are looked up one byte earlier, inside the call.
            "-o", "image lookup --verbose --address 0x102b4d1d3",
            "-o", "image lookup --verbose --address 0x102b4d177",
        }, args);
    }

    [Fact]
    public void Lldb_command_for_bash()
    {
        var report = ParseSwiftCrash();
        var command = CrashSymbolicator.BuildLldbCommand(Binary, report.AppFrames, checkUuid: false);

        Assert.Equal("lldb '--batch' '--no-lldbinit' "
            + "'-o' 'target create --arch arm64 \"/mnt/c/Projects/CrashDemo/xtool/CrashDemo.app/CrashDemo\"' "
            + "'-o' 'target modules load --file \"CrashDemo\" __TEXT 0x102b48000' "
            + "'-o' 'image lookup --verbose --address 0x102b4d1d3' "
            + "'-o' 'image lookup --verbose --address 0x102b4d177' 2>&1", command);
    }

    [Fact]
    public void Lldb_quoting_survives_spaces_and_quotes()
    {
        var frames = new[] { new CrashFrame { Index = 0, Image = "My App", ImageBase = 0x1000, ImageOffset = 0x10 } };
        var command = CrashSymbolicator.BuildLldbCommand("/mnt/c/Bob's \"Apps\"/xtool/My App.app/My App", frames);

        Assert.Equal("lldb '--batch' '--no-lldbinit' "
            + "'-o' 'target create --arch arm64 \"/mnt/c/Bob'\\''s \\\"Apps\\\"/xtool/My App.app/My App\"' "
            + "'-o' 'target modules load --file \"My App\" __TEXT 0x1000' "
            + "'-o' 'image lookup --verbose --address 0x1010' 2>&1", command);
    }

    [Fact]
    public void Nothing_to_look_up_without_frames_of_the_binary()
    {
        var report = ParseSwiftCrash();
        Assert.Empty(CrashSymbolicator.BuildLldbArguments("/mnt/c/Projects/Other/xtool/Other.app/Other", report.CrashedThread));
        Assert.Null(CrashSymbolicator.BuildLldbCommand(Binary, []));
    }

    [Fact]
    public void Lldb_output_symbolicates_the_app_frames()
    {
        var report = ParseSwiftCrash();
        var frames = report.CrashedThread.ToList();

        Assert.Equal(2, CrashSymbolicator.ApplyLldbOutput(LldbDebugOutput, frames));
        Assert.Null(CrashSymbolicator.DescribeLldbError(LldbDebugOutput));

        var crash = frames[2];
        Assert.Equal("ContentView.crash(at:)", crash.Symbol);
        Assert.Equal(76UL, crash.SymbolOffset);
        Assert.Equal("/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift", crash.File);
        Assert.Equal(17, crash.Line);
        Assert.Equal(26, crash.Column);
        Assert.Equal("ContentView.swift:17", crash.Location);
        Assert.Equal("2   CrashDemo                      0x0000000102b4d1d4 ContentView.crash(at:) + 76 (ContentView.swift:17)", crash.ToString());

        var closure = frames[3];
        Assert.Equal("closure #1 in closure #1 in ContentView.body.getter", closure.Symbol);
        Assert.Equal(44UL, closure.SymbolOffset);
        Assert.Equal(10, closure.Line);
        Assert.Equal(17, closure.Column);

        // System frames are untouched.
        Assert.Equal("_assertionFailure(_:_:file:line:flags:)", frames[0].Symbol);
        Assert.Null(frames[0].File);

        Assert.Equal("CrashDemo: EXC_BREAKPOINT (SIGTRAP) in ContentView.crash(at:)", report.Summary);
    }

    [Fact]
    public void Inlined_code_points_at_the_apps_own_line()
    {
        var frame = new CrashFrame { Index = 0, Image = "CrashDemo", ImageBase = 0x102b48000, ImageOffset = 0x4770 };

        Assert.Equal(1, CrashSymbolicator.ApplyLldbOutput(LldbInlinedOutput, [frame]));
        Assert.Equal("ContentView.crash(at:)", frame.Symbol);
        Assert.Null(frame.SymbolOffset);
        Assert.Equal("/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift", frame.File);
        Assert.Equal(17, frame.Line);
        Assert.Equal(26, frame.Column);
    }

    [Fact]
    public void Short_lookup_output_gives_the_file_name()
    {
        const string output = """
            (lldb) image lookup --address 0x102b4d1b0
                  Address: CrashDemo[0x00000001000051b0] (CrashDemo.__TEXT.__text + 4528)
                  Summary: CrashDemo`CrashDemo.ContentView.crash(at: Swift.Int) -> () + 40 at ContentView.swift:17:26
            (lldb) image lookup --address 0x102b4c060
                  Address: CrashDemo[0x0000000100004060] (CrashDemo.__TEXT.__text + 96)
                  Summary: CrashDemo`outlined init with copy of SwiftUI.LazyState<Swift.Array<Swift.Int>> + 68 at <compiler-generated>
            """;
        var crash = new CrashFrame { Index = 0, Image = "CrashDemo", ImageBase = 0x102b48000, ImageOffset = 0x51b0 };
        var outlined = new CrashFrame { Index = 1, Image = "CrashDemo", ImageBase = 0x102b48000, ImageOffset = 0x4061 };

        Assert.Equal(2, CrashSymbolicator.ApplyLldbOutput(output, [crash, outlined]));
        Assert.Equal("ContentView.crash(at:)", crash.Symbol);
        Assert.Equal(40UL, crash.SymbolOffset);
        Assert.Equal("ContentView.swift", crash.File);
        Assert.Equal(17, crash.Line);
        Assert.Equal("outlined init with copy of SwiftUI.LazyState<Swift.Array<Swift.Int>>", outlined.Symbol);
        Assert.Equal(69UL, outlined.SymbolOffset);
        Assert.Null(outlined.File);
        Assert.Null(outlined.Line);
    }

    [Fact]
    public void Wrong_build_changes_nothing_and_says_why()
    {
        var report = ParseSwiftCrash();
        var frames = report.CrashedThread.ToList();

        Assert.Equal(0, CrashSymbolicator.ApplyLldbOutput(LldbWrongBuildOutput, frames));
        Assert.Null(frames[2].Symbol);
        Assert.Contains("not the build that crashed", CrashSymbolicator.DescribeLldbError(LldbWrongBuildOutput));
        Assert.Contains("not found", CrashSymbolicator.DescribeLldbError(LldbMissingBinaryOutput));
    }

    [Theory]
    [InlineData("CrashDemo.ContentView.crash(at: Swift.Int) -> ()", "ContentView.crash(at:)")]
    [InlineData("closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some",
        "closure #1 in closure #1 in ContentView.body.getter")]
    [InlineData("partial apply forwarder for closure #1 @Swift.MainActor () -> () in closure #1 () -> SwiftUI.TupleView<(SwiftUI.Text, SwiftUI.Button<SwiftUI.Text>)> in CrashDemo.ContentView.body.getter : some",
        "partial apply for closure #1 in closure #1 in ContentView.body.getter")]
    [InlineData("CrashDemo.ContentView.items.getter : Swift.Array<Swift.Int>", "ContentView.items.getter")]
    [InlineData("static CrashDemo.CrashDemoApp.$main() -> ()", "static CrashDemoApp.$main()")]
    [InlineData("SwiftUI.WindowGroup.init(makeContent: () -> τ_0_0) -> SwiftUI.WindowGroup<τ_0_0>", "WindowGroup.init(makeContent:)")]
    [InlineData("Swift._stdlib_isOSVersionAtLeast_AEIC(Builtin.Word, Builtin.Word, Builtin.Word) -> Builtin.Int1", "_stdlib_isOSVersionAtLeast_AEIC(_:_:_:)")]
    [InlineData("CrashDemo.Model.load(from: Foundation.URL, retries: Swift.Int) async throws -> Swift.Array<CrashDemo.Item>", "Model.load(from:retries:)")]
    [InlineData("protocol witness for SwiftUI.View.body.getter : A.Body in conformance CrashDemo.ContentView : SwiftUI.View in CrashDemo",
        "protocol witness for View.body.getter in conformance ContentView")]
    [InlineData("default argument 0 of SwiftUI.View.padding(SwiftUI.Edge.Set, Swift.Optional<CoreGraphics.CGFloat>) -> some",
        "default argument 0 of View.padding(_:_:)")]
    [InlineData("CrashDemo.ContentView.__deallocating_deinit", "ContentView.__deallocating_deinit")]
    [InlineData("main", "main")]
    [InlineData("_mh_execute_header", "_mh_execute_header")]
    [InlineData("-[AppDelegate application:didFinishLaunchingWithOptions:]", "-[AppDelegate application:didFinishLaunchingWithOptions:]")]
    [InlineData("foo::bar(int) const", "foo::bar(int) const")]
    [InlineData("compute.cold.1", "compute.cold.1")]
    [InlineData("outlined copy of SwiftUI.Text.Storage", "outlined copy of SwiftUI.Text.Storage")]
    [InlineData("static CrashDemo.Version.< infix(CrashDemo.Version, CrashDemo.Version) -> Swift.Bool", "static CrashDemo.Version.< infix(CrashDemo.Version, CrashDemo.Version) -> Swift.Bool")]
    public void Swift_names_are_shortened_like_crash_reports(string lldbName, string expected)
    {
        Assert.Equal(expected, CrashSymbolicator.SimplifySymbol(lldbName));
    }
}
