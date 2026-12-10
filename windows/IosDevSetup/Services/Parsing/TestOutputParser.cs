using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public enum TestFramework { XCTest, SwiftTesting }

public enum TestStatus { Running, Passed, Failed, Skipped }

/// <summary>A failed assertion, thrown error or crash of one test.</summary>
public sealed record TestFailure
{
    /// <summary>Windows path of the source file, or null when it is unknown.</summary>
    public string? File { get; init; }
    /// <summary>The file's name as printed ("CalcTests.swift"), also when <see cref="File"/> is unknown.</summary>
    public string? FileName { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
    public string Message { get; init; } = "";
    /// <summary>Swift Testing's "↳" lines: the #expect comment and the values of the expression.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];
    /// <summary>The arguments of a parameterized Swift Testing case, e.g. "n → 3".</summary>
    public string? Arguments { get; init; }

    /// <summary>"CalcTests.swift:9:5", or "" without a location.</summary>
    public string Location => FileName == null ? ""
        : Line == null ? FileName
        : Column == null ? $"{FileName}:{Line}" : $"{FileName}:{Line}:{Column}";
}

/// <summary>
/// One test as the output last described it. Immutable: the parser hands out a new instance on each
/// change, with the same <see cref="Id"/>.
/// </summary>
public sealed record TestResult
{
    /// <summary>Stable key within a run, e.g. "XCTest:CalcTests.testAdd" or "SwiftTesting:addition()".</summary>
    public required string Id { get; init; }
    /// <summary>The XCTestCase class. Null for Swift Testing, whose output doesn't say.</summary>
    public string? Suite { get; init; }
    /// <summary>"testAdd", "addition()", "parameterized(n:)" or a display name without quotes.</summary>
    public required string Name { get; init; }
    public TestFramework Framework { get; init; }
    public TestStatus Status { get; init; }
    /// <summary>Seconds, when the output gave them.</summary>
    public double? Duration { get; init; }
    public IReadOnlyList<TestFailure> Failures { get; init; } = [];
    public string? SkipReason { get; init; }

    public string FullName => Suite == null ? Name : $"{Suite}.{Name}";
}

public sealed record TestRunSummary
{
    public int Total { get; init; }
    public int PassedCount { get; init; }
    public int FailedCount { get; init; }
    public int SkippedCount { get; init; }
    public int RunningCount { get; init; }
    /// <summary>"Build complete!" was printed.</summary>
    public bool BuildComplete { get; init; }
    /// <summary>The build failed, so no test ran (the diagnostics are <see cref="IssueParser"/>'s job).</summary>
    public bool BuildFailed { get; init; }
    /// <summary>A test process crashed; tests it was running are failed.</summary>
    public bool Crashed { get; init; }
    public string? CrashMessage { get; init; }

    /// <summary>Built, at least one test ran, none failed, none crashed and none is still running.</summary>
    public bool Passed => !BuildFailed && !Crashed && Total > 0 && FailedCount == 0 && RunningCount == 0;
}

/// <summary>
/// Reads the output of <c>swift test</c> on Linux (XCTest, then Swift Testing, in the same run), one line
/// at a time, with ANSI colours already removed. <see cref="Feed"/> may be called from several threads
/// (stdout and stderr). Call <see cref="Complete"/> when the process exits.
/// </summary>
public sealed partial class TestOutputParser
{
    public const int MaxResults = 10000;
    private const int MaxFailures = 100;
    private const int MaxDetails = 50;
    private const int MaxLineLength = 8000;

    // ------------------------------------------------------------------ build
    [GeneratedRegex(@"^Build complete!")]
    private static partial Regex BuildCompleteRegex();

    // Before any test: "error: Build failed", "error: fatalError", a compiler error, a link error...
    [GeneratedRegex(@"^(?:error|fatal error): |: (?:error|fatal error): ")]
    private static partial Regex BuildErrorRegex();

    // ------------------------------------------------------------------ XCTest
    // Test Case 'CalcTests.testAdd' started at 2026-12-10 10:35:21.544
    // Test Case 'CalcTests.testAdd' failed (0.001 seconds)
    [GeneratedRegex(@"^Test Case '(?<suite>[^']+)\.(?<name>[^'.]+)' (?:started|(?<status>passed|failed|skipped) \((?<secs>\d+(?:\.\d+)?) seconds\))")]
    private static partial Regex XcCaseRegex();

    // /mnt/c/App/Tests/AppTests/CalcTests.swift:10: error: CalcTests.testAdd : XCTAssertEqual failed: ("4") is not equal to ("5")
    // <EXPR>:0: error: CalcTests.testDivide : threw error "divisionByZero"
    [GeneratedRegex(@"^(?<file>.+?):(?<line>\d+): error: (?<suite>[^\s:]+)\.(?<name>[^\s.:]+) : (?<msg>.*)$")]
    private static partial Regex XcFailureRegex();

    // /mnt/c/App/Tests/AppTests/CalcTests.swift:18: CalcTests.testSkip : Test skipped - Needs a device
    [GeneratedRegex(@"^(?:.+?:\d+: )?(?<suite>[^\s:]+)\.(?<name>[^\s.:]+) : Test skipped(?: - (?<reason>.*))?$")]
    private static partial Regex XcSkipRegex();

    // swift test --parallel, when a test ends: [3/6] Testing AppTests.CalcTests/testAdd
    [GeneratedRegex(@"^\[\d+/\d+\] Testing (?:[^\s./]+\.)?(?<suite>[^\s/]+)/(?<name>[^\s/]+)$")]
    private static partial Regex XcParallelRegex();

    // ------------------------------------------------------------------ Swift Testing
    // A symbol (◇ ✔ ✘ ➜ ↳ ━ ⎙ ± ⚠︎), a space, the event.
    [GeneratedRegex(@"^(?<sym>[◇✔✘➜↳━⎙±]|⚠︎?) (?<body>.*)$")]
    private static partial Regex StEventRegex();

    // Test run started.  /  Test run with 12 tests in 2 suites failed after 0.001 seconds with 7 issues.
    [GeneratedRegex(@"^Test run (?:(?<started>started)\.$|with \d+ tests?\b)")]
    private static partial Regex StRunRegex();

    // Test expectFails() recorded an issue at CalcTests.swift:9:5: Expectation failed: add(1, 1) == 3
    // Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcTests.swift:23:5: Expectation failed: n < 3
    [GeneratedRegex(@"^Test (?<name>.+?) recorded (?<kind>an issue|a known issue|a warning)(?: with (?<args>.+?))?(?: at (?<file>[^:]+):(?<line>\d+):(?<col>\d+))?: (?<msg>.*)$")]
    private static partial Regex StIssueRegex();

    // Test addition() passed after 0.001 seconds.  /  Test parameterized(n:) with 3 test cases failed after ...
    [GeneratedRegex(@"^Test (?<name>.+?)(?: with \d+ test cases?)? (?<verb>passed|failed) after (?<secs>\d+(?:\.\d+)?) seconds?")]
    private static partial Regex StEndRegex();

    [GeneratedRegex(@"^Test (?<name>.+) started\.$")]
    private static partial Regex StStartedRegex();

    // Test disabledTest() skipped: "Not ready yet"
    [GeneratedRegex(@"^Test (?<name>.+?) skipped(?:: ""(?<reason>.*)""|\.)?$")]
    private static partial Regex StSkippedRegex();

    // Verbose output names display-named tests: "Adds numbers" (aka 'addition()')
    [GeneratedRegex(@" \(aka '[^']*'\)$")]
    private static partial Regex AkaRegex();

    // "1 argument n → 3" / "2 arguments a → 1, b → 2"
    [GeneratedRegex(@"^\d+ arguments? ")]
    private static partial Regex ArgumentCountRegex();

    // ------------------------------------------------------------------ crashes
    // Swift/ContiguousArrayBuffer.swift:695: Fatal error: Index out of range
    [GeneratedRegex(@"^(?:(?<file>[^\s:][^:]*):(?<line>\d+): )?Fatal error(?:: (?<msg>.*))?$")]
    private static partial Regex FatalErrorRegex();

    // *** Program crashed: Illegal instruction at 0x000072b4dcb7327f ***
    [GeneratedRegex(@"^\*\*\* Program crashed: (?<msg>.+?)(?: at 0x[0-9a-fA-F]+)? \*\*\*$")]
    private static partial Regex ProgramCrashedRegex();

    // Thread 0 "CalcTests-test-" crashed:  /  Thread 1 "DispatchWorker":
    [GeneratedRegex(@"^Thread \d+(?: .*)?:$")]
    private static partial Regex ThreadRegex();

    // 3 [ra]   0x000072b4dd2b90e4 CrashTests.testCrash() + 499 in AppTests.so at /mnt/c/App/Tests/AppTests/CrashTests.swift:10:23
    [GeneratedRegex(@"^\s*\d+ +(?:\[\w+\] *)*0x[0-9a-fA-F]+ (?<sym>.+?)(?: \+ \d+)? in \S+ at (?<path>/.+?):(?<line>\d+)(?::(?<col>\d+))?$")]
    private static partial Regex FrameRegex();

    // error: Process '/mnt/c/App/.build/.../AppPackageTests-test-runner' exited with unexpected signal code 4
    // (stderr, so 2>&1 can splice it into another line).
    [GeneratedRegex(@"(?:Process '(?<cmd>[^']*)' )?[Ee]xited with (?:unexpected )?signal code (?<sig>\d+)")]
    private static partial Regex ExitSignalRegex();

    private sealed class Crash
    {
        public TestFailure Failure = new();
        /// <summary>The test that crashed, once known.</summary>
        public string? TargetId;
        public bool ProgramCrashed;
        /// <summary>Reading the crashed thread's frames.</summary>
        public bool InCrashedThread;
        /// <summary>The failure points at a frame in the project.</summary>
        public bool InUserCode;
    }

    private readonly object _gate = new();
    private readonly List<TestResult> _results = [];
    private readonly Dictionary<string, int> _index = [];
    // --parallel: tests that ended without saying how; passed unless their output says otherwise.
    private readonly HashSet<string> _parallelEnded = [];
    // Which failure of a test is its crash (replaced when the backtrace says more).
    private readonly Dictionary<string, int> _crashFailure = [];
    private readonly ConcurrentDictionary<string, string?> _found = new();
    private string? _currentXcTest;
    private (string Id, int Failure)? _lastIssue;
    private Crash? _crash;
    private bool _swiftTesting, _buildComplete, _buildFailed, _crashed;
    private string? _crashMessage, _crashSignal;
    private int _version;

    /// <summary>Windows folder of the package (where Package.swift is).</summary>
    public string? BaseDir { get; set; }

    /// <summary>WSL distribution, for Linux paths outside /mnt.</summary>
    public string Distro { get; set; } = "Ubuntu";

    /// <summary>
    /// Finds the Windows path of a file Swift Testing names only by file name ("CalcTests.swift") or file
    /// ID ("AppTests/CalcTests.swift"). Without it, <see cref="FindSourceFile"/> searches
    /// <see cref="BaseDir"/>. Called on the feeding thread.
    /// </summary>
    public Func<string, string?>? ResolveFile { get; set; }

    /// <summary>Goes up each time the results change (a cheap way to poll from the UI).</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>The tests in the order the output first mentioned them.</summary>
    public IReadOnlyList<TestResult> Results
    {
        get { lock (_gate) return _results.ToArray(); }
    }

    public TestRunSummary Summary
    {
        get
        {
            lock (_gate)
            {
                int passed = 0, failed = 0, skipped = 0, running = 0;
                foreach (var r in _results)
                {
                    switch (r.Status)
                    {
                        case TestStatus.Passed: passed++; break;
                        case TestStatus.Failed: failed++; break;
                        case TestStatus.Skipped: skipped++; break;
                        default: running++; break;
                    }
                }
                return new TestRunSummary
                {
                    Total = _results.Count,
                    PassedCount = passed,
                    FailedCount = failed,
                    SkippedCount = skipped,
                    RunningCount = running,
                    BuildComplete = _buildComplete,
                    BuildFailed = _buildFailed,
                    Crashed = _crashed,
                    CrashMessage = !_crashed ? null : _crashMessage ?? $"A test process crashed (signal {_crashSignal}).",
                };
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _results.Clear();
            _index.Clear();
            _parallelEnded.Clear();
            _crashFailure.Clear();
            _found.Clear();
            _currentXcTest = null;
            _lastIssue = null;
            _crash = null;
            _swiftTesting = _buildComplete = _buildFailed = _crashed = false;
            _crashMessage = _crashSignal = null;
            _version++;
        }
    }

    /// <summary>
    /// The process exited (or was stopped): tests that --parallel ended silently passed, tests still
    /// running didn't finish and are failed.
    /// </summary>
    public void Complete()
    {
        lock (_gate)
        {
            FinishParallel();
            for (var i = 0; i < _results.Count; i++)
                if (_results[i].Status == TestStatus.Running)
                    Fail(i, new TestFailure { Message = "Did not finish." });
            _crash = null;
            _lastIssue = null;
            _version++;
        }
    }

    /// <summary>
    /// Reads one output line. Returns the test it changed, if any; lines that change several tests at once
    /// (a crash, the end of --parallel XCTest) return null, so read <see cref="Results"/> again.
    /// </summary>
    public TestResult? Feed(string line)
    {
        if (string.IsNullOrEmpty(line) || line.Length > MaxLineLength) return null;
        line = line.TrimEnd();
        if (line.Length == 0) return null;

        var m = StEventRegex().Match(line);
        if (m.Success) return FeedSwiftTesting(m.Groups["sym"].Value, m.Groups["body"].Value);

        if (line.StartsWith("Test Case '", StringComparison.Ordinal))
        {
            m = XcCaseRegex().Match(line);
            return m.Success ? OnXcCase(m) : null;
        }
        if (line.Contains(": error: ", StringComparison.Ordinal) && (m = XcFailureRegex().Match(line)).Success)
            return OnXcFailure(m);
        if (line.Contains(" : Test skipped", StringComparison.Ordinal) && (m = XcSkipRegex().Match(line)).Success)
            return OnXcSkip(m);
        if (line.StartsWith('[') && (m = XcParallelRegex().Match(line)).Success)
            return OnXcParallelEnded(m.Groups["suite"].Value, m.Groups["name"].Value);

        if (line.Contains("signal code", StringComparison.Ordinal) && (m = ExitSignalRegex().Match(line)).Success)
        {
            OnExitSignal(m.Groups["cmd"].Success ? m.Groups["cmd"].Value : null, m.Groups["sig"].Value);
            return null;
        }
        if (line.Contains("Fatal error", StringComparison.Ordinal) && (m = FatalErrorRegex().Match(line)).Success)
            return OnFatalError(m);
        if ((m = ProgramCrashedRegex().Match(line)).Success)
            return OnProgramCrashed(m.Groups["msg"].Value);
        if (ThreadRegex().IsMatch(line) || line == "Registers:")
        {
            lock (_gate)
                if (_crash != null) _crash.InCrashedThread = line.EndsWith(" crashed:", StringComparison.Ordinal);
            return null;
        }
        if ((m = FrameRegex().Match(line)).Success)
            return OnFrame(m);

        lock (_gate)
        {
            if (!_buildComplete && _results.Count == 0 && !_swiftTesting)
            {
                if (BuildCompleteRegex().IsMatch(line)) { _buildComplete = true; _version++; }
                else if (!_buildFailed && BuildErrorRegex().IsMatch(line)) { _buildFailed = true; _version++; }
            }
            // The last line of a run with failures; --parallel XCTest has printed everything by then.
            else if (line.StartsWith("Note: Some test targets reported failures", StringComparison.Ordinal))
                FinishParallel();
        }
        return null;
    }

    // ------------------------------------------------------------------ Swift Testing
    private TestResult? FeedSwiftTesting(string symbol, string body)
    {
        if (symbol == "↳") // ↳ details of the issue just recorded
        {
            lock (_gate) return AddDetail(body);
        }

        var m = StRunRegex().Match(body);
        if (m.Success)
        {
            lock (_gate)
            {
                _lastIssue = null;
                if (m.Groups["started"].Success)
                {
                    _swiftTesting = true;
                    _currentXcTest = null;
                    _crash = null;
                    FinishParallel();
                    _version++;
                }
            }
            return null;
        }

        // Suites, the cases of parameterized tests (their test reports the outcome), attachments.
        if (!body.StartsWith("Test ", StringComparison.Ordinal) || body.StartsWith("Test case passing ", StringComparison.Ordinal))
        {
            lock (_gate) _lastIssue = null;
            return null;
        }

        if ((m = StIssueRegex().Match(body)).Success)
        {
            if (m.Groups["kind"].Value != "an issue") // known issues and warnings don't fail the test
            {
                lock (_gate) _lastIssue = null;
                return null;
            }
            var file = m.Groups["file"].Success ? m.Groups["file"].Value : null;
            var args = m.Groups["args"].Success ? ArgumentCountRegex().Replace(m.Groups["args"].Value, "") : null;
            var failure = new TestFailure
            {
                File = file == null ? null : Locate(file),
                FileName = file == null ? null : FileNameOf(file),
                Line = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture) : null,
                Column = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, CultureInfo.InvariantCulture) : null,
                Message = m.Groups["msg"].Value.Trim(),
                Arguments = args,
            };
            var name = CleanName(m.Groups["name"].Value);
            lock (_gate) return AddFailure(StId(name), null, name, TestFramework.SwiftTesting, failure);
        }

        if ((m = StEndRegex().Match(body)).Success)
        {
            var name = CleanName(m.Groups["name"].Value);
            var status = m.Groups["verb"].Value == "passed" ? TestStatus.Passed : TestStatus.Failed;
            lock (_gate)
            {
                _lastIssue = null;
                var i = IndexOf(StId(name), null, name, TestFramework.SwiftTesting);
                return i < 0 ? null : Set(i, _results[i] with { Status = status, Duration = Seconds(m.Groups["secs"].Value) });
            }
        }

        if ((m = StStartedRegex().Match(body)).Success)
        {
            var name = CleanName(m.Groups["name"].Value);
            lock (_gate)
            {
                _lastIssue = null;
                var i = IndexOf(StId(name), null, name, TestFramework.SwiftTesting);
                return i < 0 ? null : _results[i];
            }
        }

        if ((m = StSkippedRegex().Match(body)).Success)
        {
            var name = CleanName(m.Groups["name"].Value);
            var reason = m.Groups["reason"].Success ? m.Groups["reason"].Value : null;
            lock (_gate)
            {
                _lastIssue = null;
                var i = IndexOf(StId(name), null, name, TestFramework.SwiftTesting);
                return i < 0 ? null : Set(i, _results[i] with { Status = TestStatus.Skipped, SkipReason = reason });
            }
        }

        lock (_gate) _lastIssue = null;
        return null;
    }

    private TestResult? AddDetail(string text)
    {
        if (_lastIssue is not { } last || !_index.TryGetValue(last.Id, out var i)) return null;
        var k = last.Failure;
        var r = _results[i];
        if (k >= r.Failures.Count || r.Failures[k].Details.Count >= MaxDetails) return null;
        var failures = r.Failures.ToArray();
        failures[k] = failures[k] with { Details = [.. failures[k].Details, text] };
        return Set(i, r with { Failures = failures });
    }

    private static string CleanName(string name)
    {
        name = AkaRegex().Replace(name, "");
        return name.Length >= 2 && name[0] == '"' && name[^1] == '"' ? name[1..^1] : name;
    }

    // ------------------------------------------------------------------ XCTest
    private TestResult? OnXcCase(Match m)
    {
        var suite = m.Groups["suite"].Value;
        var name = m.Groups["name"].Value;
        var id = XcId(suite, name);
        lock (_gate)
        {
            _lastIssue = null;
            var i = IndexOf(id, suite, name, TestFramework.XCTest);
            if (i < 0) return null;
            if (!m.Groups["status"].Success)
            {
                // Started. Never downgrades: --parallel prints a test's output after it ended.
                _currentXcTest = id;
                _crash = null;
                return _results[i];
            }
            if (_currentXcTest == id) _currentXcTest = null;
            _parallelEnded.Remove(id);
            var status = m.Groups["status"].Value switch
            {
                "passed" => TestStatus.Passed,
                "skipped" => TestStatus.Skipped,
                _ => TestStatus.Failed,
            };
            return Set(i, _results[i] with { Status = status, Duration = Seconds(m.Groups["secs"].Value) });
        }
    }

    private TestResult? OnXcFailure(Match m)
    {
        var file = m.Groups["file"].Value;
        var line = int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture);
        var known = file != "<EXPR>" && line > 0;
        var message = m.Groups["msg"].Value.Trim();
        if (message.EndsWith(" -", StringComparison.Ordinal)) message = message[..^2]; // "XCTAssertTrue failed - "
        var failure = new TestFailure
        {
            File = known ? Locate(file) : null,
            FileName = known ? FileNameOf(file) : null,
            Line = known ? line : null,
            Message = message,
        };
        var suite = m.Groups["suite"].Value;
        var name = m.Groups["name"].Value;
        lock (_gate)
        {
            var r = AddFailure(XcId(suite, name), suite, name, TestFramework.XCTest, failure);
            _lastIssue = null;
            return r;
        }
    }

    private TestResult? OnXcSkip(Match m)
    {
        var suite = m.Groups["suite"].Value;
        var name = m.Groups["name"].Value;
        var reason = m.Groups["reason"].Success ? m.Groups["reason"].Value.Trim() : null;
        lock (_gate)
        {
            var i = IndexOf(XcId(suite, name), suite, name, TestFramework.XCTest);
            return i < 0 ? null : Set(i, _results[i] with { SkipReason = string.IsNullOrEmpty(reason) ? null : reason });
        }
    }

    private TestResult? OnXcParallelEnded(string suite, string name)
    {
        var id = XcId(suite, name);
        lock (_gate)
        {
            var i = IndexOf(id, suite, name, TestFramework.XCTest);
            if (i < 0) return null;
            if (_results[i].Status == TestStatus.Running) _parallelEnded.Add(id);
            return _results[i];
        }
    }

    // --parallel prints only the output of tests that failed; the others passed (or were skipped).
    private void FinishParallel()
    {
        foreach (var id in _parallelEnded)
            if (_index.TryGetValue(id, out var i) && _results[i].Status == TestStatus.Running)
                Set(i, _results[i] with { Status = TestStatus.Passed });
        _parallelEnded.Clear();
    }

    // ------------------------------------------------------------------ crashes
    private TestResult? OnFatalError(Match m)
    {
        var file = m.Groups["file"].Success ? m.Groups["file"].Value : null;
        var message = m.Groups["msg"].Success ? "Fatal error: " + m.Groups["msg"].Value.Trim() : "Fatal error";
        var failure = new TestFailure
        {
            File = file == null ? null : Locate(file),
            FileName = file == null ? null : FileNameOf(file),
            Line = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture) : null,
            Message = message,
        };
        lock (_gate)
        {
            // XCTest runs one test at a time; Swift Testing's culprit is found in the backtrace.
            _crash = new Crash { Failure = failure, TargetId = _swiftTesting ? null : _currentXcTest };
            _crashMessage ??= message;
            _lastIssue = null;
            _version++;
            return _crash.TargetId == null ? null : SetCrashFailure(_crash.TargetId, failure);
        }
    }

    private TestResult? OnProgramCrashed(string message)
    {
        lock (_gate)
        {
            if (_crash is { ProgramCrashed: false })
            {
                _crash.ProgramCrashed = true;
                return null;
            }
            _crash = new Crash
            {
                Failure = new TestFailure { Message = "Crashed: " + message },
                TargetId = _swiftTesting ? null : _currentXcTest,
                ProgramCrashed = true,
            };
            _crashMessage ??= _crash.Failure.Message;
            _version++;
            return _crash.TargetId == null ? null : SetCrashFailure(_crash.TargetId, _crash.Failure);
        }
    }

    private TestResult? OnFrame(Match m)
    {
        var path = m.Groups["path"].Value;
        if (!IsProjectPath(path)) return null;
        var symbol = m.Groups["sym"].Value.Trim();
        lock (_gate)
        {
            var crash = _crash;
            if (crash is not { InCrashedThread: true }) return null;
            TestResult? changed = null;
            if (!crash.InUserCode)
            {
                // The deepest frame in the project is where it crashed.
                crash.InUserCode = true;
                crash.Failure = crash.Failure with
                {
                    File = PathMap.ToWindows(path, BaseDir, Distro),
                    FileName = FileNameOf(path),
                    Line = int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture),
                    Column = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, CultureInfo.InvariantCulture) : null,
                };
                if (crash.TargetId != null) changed = SetCrashFailure(crash.TargetId, crash.Failure);
            }
            if (crash.TargetId == null && FindRunningTest(symbol) is { } id)
            {
                crash.TargetId = id;
                changed = SetCrashFailure(id, crash.Failure);
            }
            return changed;
        }
    }

    private void OnExitSignal(string? command, string signal)
    {
        lock (_gate)
        {
            var crash = _crash;
            _crash = null;
            _crashed = true;
            _crashSignal ??= signal;
            _lastIssue = null;
            _version++;
            var crashFailure = crash?.Failure ?? new TestFailure { Message = $"Crashed (signal {signal})." };

            // --parallel runs each XCTest in its own process: ".../AppPackageTests-test-runner AppTests.CalcTests/testAdd"
            var words = command?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
            if (words.Length > 1 && !words[^1].StartsWith('-') && XcParallelRegex().Match("[1/1] Testing " + words[^1]) is { Success: true } p)
            {
                var suite = p.Groups["suite"].Value;
                var name = p.Groups["name"].Value;
                var id = XcId(suite, name);
                if (IndexOf(id, suite, name, TestFramework.XCTest) < 0) return;
                _parallelEnded.Remove(id);
                if (!_crashFailure.ContainsKey(id)) SetCrashFailure(id, crashFailure);
                return;
            }

            // Otherwise every test the process was running is over.
            var framework = command?.Contains("swift-testing", StringComparison.Ordinal) == true || (command == null && _swiftTesting)
                ? TestFramework.SwiftTesting : TestFramework.XCTest;
            var running = new List<int>();
            for (var i = 0; i < _results.Count; i++)
                if (_results[i] is { Status: TestStatus.Running } r && r.Framework == framework && !_parallelEnded.Contains(r.Id))
                    running.Add(i);
            var target = crash?.TargetId;
            if (target == null && running.Count == 1) target = _results[running[0]].Id;
            foreach (var i in running)
            {
                if (_results[i].Id == target) SetCrashFailure(target, crashFailure);
                else Fail(i, new TestFailure { Message = $"Did not finish: the test process crashed (signal {signal})." });
            }
            if (framework == TestFramework.XCTest) _currentXcTest = null;
        }
    }

    // A running test whose function is in this backtrace frame ("crashes()", "closure #1 in CalcTests.testAdd()").
    private string? FindRunningTest(string symbol)
    {
        foreach (var r in _results)
        {
            if (r.Status != TestStatus.Running || _parallelEnded.Contains(r.Id)) continue;
            var function = r.Framework == TestFramework.XCTest ? $"{r.Suite}.{r.Name}()" : r.Name;
            if (!function.EndsWith(')')) continue; // a display name
            var at = symbol.IndexOf(function, StringComparison.Ordinal);
            if (at < 0) continue;
            var end = at + function.Length;
            if ((at == 0 || symbol[at - 1] is ' ' or '.') && (end == symbol.Length || symbol[end] == ' ')) return r.Id;
        }
        return null;
    }

    // Not the toolchain, the build folder or macro expansions.
    private static bool IsProjectPath(string path) =>
        !path.StartsWith("//", StringComparison.Ordinal) && !path.StartsWith("/tmp/", StringComparison.Ordinal)
        && !path.StartsWith("/usr/", StringComparison.Ordinal) && !path.Contains("/.build/", StringComparison.Ordinal)
        && !path.Contains("/swiftly/", StringComparison.Ordinal);

    // ------------------------------------------------------------------ results
    private static string XcId(string suite, string name) => $"XCTest:{suite}.{name}";
    private static string StId(string name) => "SwiftTesting:" + name;

    private int IndexOf(string id, string? suite, string name, TestFramework framework)
    {
        if (_index.TryGetValue(id, out var i)) return i;
        if (_results.Count >= MaxResults) return -1;
        _results.Add(new TestResult { Id = id, Suite = suite, Name = name, Framework = framework, Status = TestStatus.Running });
        _index[id] = _results.Count - 1;
        _version++;
        return _results.Count - 1;
    }

    private TestResult Set(int i, TestResult result)
    {
        _results[i] = result;
        _version++;
        return result;
    }

    private TestResult? AddFailure(string id, string? suite, string name, TestFramework framework, TestFailure failure)
    {
        var i = IndexOf(id, suite, name, framework);
        if (i < 0) return null;
        var r = _results[i];
        if (r.Failures.Count >= MaxFailures) return r;
        _lastIssue = (id, r.Failures.Count);
        return Set(i, r with { Failures = [.. r.Failures, failure] });
    }

    private TestResult Fail(int i, TestFailure failure) =>
        Set(i, _results[i] with
        {
            Status = TestStatus.Failed,
            Failures = _results[i].Failures.Count < MaxFailures ? [.. _results[i].Failures, failure] : _results[i].Failures,
        });

    private TestResult? SetCrashFailure(string id, TestFailure failure)
    {
        if (!_index.TryGetValue(id, out var i)) return null;
        var r = _results[i];
        var failures = r.Failures.ToList();
        if (_crashFailure.TryGetValue(id, out var k) && k < failures.Count) failures[k] = failure;
        else
        {
            _crashFailure[id] = failures.Count;
            failures.Add(failure);
        }
        return Set(i, r with { Status = TestStatus.Failed, Failures = failures });
    }

    private static double? Seconds(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : null;

    private static string FileNameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    // ------------------------------------------------------------------ files
    private string? Locate(string printed)
    {
        if (printed.StartsWith('/') || (printed.Length > 2 && printed[1] == ':'))
            return PathMap.ToWindows(printed, BaseDir, Distro);
        if (ResolveFile is { } resolve) return resolve(printed);
        var baseDir = BaseDir;
        return string.IsNullOrEmpty(baseDir) ? null
            : _found.GetOrAdd(baseDir + "|" + printed, _ => FindSourceFile(baseDir, printed));
    }

    private static readonly EnumerationOptions SearchOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        MaxRecursionDepth = 12,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    /// <summary>
    /// Finds a file Swift Testing names by file name ("CalcTests.swift") or file ID
    /// ("AppTests/CalcTests.swift") in the package's Tests folder, then Sources. Null when it isn't there.
    /// </summary>
    public static string? FindSourceFile(string packageDir, string printed)
    {
        var parts = printed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var name = parts[^1];
        var module = parts.Length > 1 ? Path.DirectorySeparatorChar + parts[^2] + Path.DirectorySeparatorChar : null;
        string? other = null;
        foreach (var folder in new[] { "Tests", "Sources" })
        {
            var dir = Path.Combine(packageDir, folder);
            try
            {
                if (!LocalPath.IsSafe(dir) || !Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, name, SearchOptions))
                {
                    if (module == null || file.Contains(module, StringComparison.OrdinalIgnoreCase)) return file;
                    other ??= file;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return other;
    }
}
