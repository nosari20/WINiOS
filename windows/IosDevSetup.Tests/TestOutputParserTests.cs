using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

// The fixtures at the end are real output of `swift test` (Swift 6.4.3, Ubuntu 24.04 in WSL, piped,
// NO_COLOR=1 TERM=dumb) for a package with a library and a test target, with the paths changed to
// /mnt/c/Users/user/Projects/Calc.
public class TestOutputParserTests
{
    private const string Project = @"C:\Users\user\Projects\Calc";

    private static string TestFile(string name) => $@"{Project}\Tests\CalcTests\{name}";

    // Swift Testing prints only file names; the app would search the package (see FindSourceFile).
    private static TestOutputParser NewParser() => new()
    {
        BaseDir = Project,
        Distro = "Ubuntu",
        ResolveFile = printed => printed.StartsWith("Swift/") ? null : TestFile(Path.GetFileName(printed)),
    };

    private static IEnumerable<string> Lines(string output) => output.Split('\n').Select(l => l.TrimEnd('\r'));

    private static TestOutputParser Parse(string output)
    {
        var parser = NewParser();
        foreach (var line in Lines(output)) parser.Feed(line);
        return parser;
    }

    private static TestResult Get(TestOutputParser parser, string name) => Assert.Single(parser.Results, r => r.Name == name);

    // ------------------------------------------------------------------ a whole run

    [Fact]
    public void Serial_run_lists_xctest_then_swift_testing()
    {
        var parser = Parse(Serial);

        Assert.Equal(
            new[]
            {
                "CalcXCTests.testAddFails", "CalcXCTests.testAddPasses", "CalcXCTests.testDivideThrows",
                "CalcXCTests.testSkipped", "CalcXCTests.testTwoFailures", "CrashXCTests.testCrashes", "SlowXCTests.testSleeps",
            },
            parser.Results.Where(r => r.Framework == TestFramework.XCTest).Select(r => r.FullName));
        Assert.Equal(
            new[]
            {
                "additionWorks()", "crashes()", "deep()", "disabledTest()", "Display name test", "expectFails()",
                "expectWithComment()", "failsInsideSuite()", "insideSuite()", "knownIssue()", "parameterized(n:)",
                "requireFails()", "throwsError()",
            },
            parser.Results.Where(r => r.Framework == TestFramework.SwiftTesting).Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase));

        var summary = parser.Summary;
        Assert.Equal(20, summary.Total);
        Assert.Equal(9, summary.PassedCount);
        Assert.Equal(9, summary.FailedCount);
        Assert.Equal(2, summary.SkippedCount);
        Assert.Equal(0, summary.RunningCount);
        Assert.True(summary.BuildComplete);
        Assert.False(summary.BuildFailed);
        Assert.False(summary.Crashed);
        Assert.Null(summary.CrashMessage);
        Assert.False(summary.Passed);
    }

    [Fact]
    public void Xctest_assertion_points_at_the_windows_file()
    {
        var result = Get(Parse(Serial), "testAddFails");

        Assert.Equal("CalcXCTests", result.Suite);
        Assert.Equal(TestFramework.XCTest, result.Framework);
        Assert.Equal(TestStatus.Failed, result.Status);
        Assert.Equal(0.001, result.Duration);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(TestFile("CalcXCTests.swift"), failure.File);
        Assert.Equal("CalcXCTests.swift", failure.FileName);
        Assert.Equal(10, failure.Line);
        Assert.Null(failure.Column);
        Assert.Equal("""XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two""", failure.Message);
        Assert.Equal("CalcXCTests.swift:10", failure.Location);
    }

    [Fact]
    public void Xctest_thrown_error_has_no_location_and_failures_add_up()
    {
        var parser = Parse(Serial);

        var thrown = Assert.Single(Get(parser, "testDivideThrows").Failures);
        Assert.Null(thrown.File);
        Assert.Null(thrown.Line);
        Assert.Equal("threw error \"divisionByZero\"", thrown.Message);
        Assert.Equal("", thrown.Location);

        var two = Get(parser, "testTwoFailures");
        Assert.Equal(new[] { "XCTAssertTrue failed", "failed - Something went wrong" }, two.Failures.Select(f => f.Message));
        Assert.Equal(new int?[] { 22, 23 }, two.Failures.Select(f => f.Line));
    }

    [Fact]
    public void Xctest_skip_keeps_its_reason()
    {
        var parser = Parse(Serial);

        var skipped = Get(parser, "testSkipped");
        Assert.Equal(TestStatus.Skipped, skipped.Status);
        Assert.Equal("Needs a device", skipped.SkipReason);
        Assert.Empty(skipped.Failures);
        Assert.Equal(0.2, Get(parser, "testSleeps").Duration);
    }

    [Fact]
    public void Swift_testing_statuses()
    {
        var parser = Parse(Serial);

        var addition = Get(parser, "additionWorks()");
        Assert.Equal(TestFramework.SwiftTesting, addition.Framework);
        Assert.Null(addition.Suite);
        Assert.Equal(TestStatus.Passed, addition.Status);
        Assert.Equal(0.001, addition.Duration);

        Assert.Equal(TestStatus.Passed, Get(parser, "Display name test").Status);
        Assert.Equal(TestStatus.Passed, Get(parser, "insideSuite()").Status);

        var disabled = Get(parser, "disabledTest()");
        Assert.Equal(TestStatus.Skipped, disabled.Status);
        Assert.Equal("Not ready yet", disabled.SkipReason);

        // withKnownIssue: passes, and its issue isn't a failure.
        var known = Get(parser, "knownIssue()");
        Assert.Equal(TestStatus.Passed, known.Status);
        Assert.Empty(known.Failures);

        // Suites aren't tests.
        Assert.DoesNotContain(parser.Results, r => r.Name is "ArithmeticSuite" or "Nested things");
    }

    [Fact]
    public void Swift_testing_issue_has_location_and_details()
    {
        var parser = Parse(Serial);

        var expect = Get(parser, "expectFails()");
        Assert.Equal(TestStatus.Failed, expect.Status);
        var failure = Assert.Single(expect.Failures);
        Assert.Equal(TestFile("CalcSwiftTests.swift"), failure.File);
        Assert.Equal("CalcSwiftTests.swift:9:5", failure.Location);
        Assert.Equal("Expectation failed: add(1, 1) == 3", failure.Message);
        Assert.Equal(new[] { "add(1, 1) == 3 → false", "  add(1, 1) → 2" }, failure.Details);

        Assert.Equal("math is hard", Get(parser, "expectWithComment()").Failures[0].Details[0]);

        var require = Assert.Single(Get(parser, "requireFails()").Failures);
        Assert.Equal("Expectation failed: half(3)", require.Message);
        Assert.Equal(13, require.Line);
        Assert.Equal(21, require.Column);

        var caught = Assert.Single(Get(parser, "throwsError()").Failures);
        Assert.Equal("Caught error: .divisionByZero", caught.Message);
        Assert.Equal("CalcSwiftTests.swift:26:2", caught.Location);
        Assert.Empty(caught.Details);

        // The known issue printed right after this one: its "↳" lines don't land here.
        Assert.Equal(
            new[] { "add(3, 3) == 7 → false", "  add(3, 3) → 6" },
            Assert.Single(Get(parser, "failsInsideSuite()").Failures).Details);
    }

    [Fact]
    public void Parameterized_test_is_one_result_with_the_failing_arguments()
    {
        var parser = Parse(Serial);

        var result = Get(parser, "parameterized(n:)");
        Assert.Equal(TestStatus.Failed, result.Status);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("n → 3", failure.Arguments);
        Assert.Equal("Expectation failed: n < 3", failure.Message);
        Assert.Equal(23, failure.Line);
        Assert.DoesNotContain(parser.Results, r => r.Name.Contains("argument"));
    }

    [Fact]
    public void Feed_returns_each_update_while_running()
    {
        var parser = NewParser();
        var updates = Lines(Serial).Select(parser.Feed).OfType<TestResult>().ToList();

        var xc = updates.Where(r => r.Name == "testAddFails").ToList();
        Assert.Equal(new[] { TestStatus.Running, TestStatus.Running, TestStatus.Failed }, xc.Select(r => r.Status));
        Assert.Empty(xc[0].Failures); // snapshots don't change afterwards
        Assert.Single(xc[1].Failures);

        var st = updates.Where(r => r.Name == "expectFails()").ToList();
        Assert.Equal(new[] { TestStatus.Running, TestStatus.Running, TestStatus.Running, TestStatus.Running, TestStatus.Failed },
            st.Select(r => r.Status));
        Assert.Equal(new[] { 0, 0, 1, 2, 2 }, st.Select(r => r.Failures.Count == 0 ? 0 : r.Failures[0].Details.Count));
        Assert.All(st, r => Assert.Equal("SwiftTesting:expectFails()", r.Id));
    }

    // ------------------------------------------------------------------ other runs

    [Fact]
    public void Parallel_xctest_passes_silent_tests_once_xctest_is_over()
    {
        var parser = NewParser();
        var lines = Lines(ParallelRun).ToList();
        var swiftTesting = lines.FindIndex(l => l.StartsWith("◇ Test run started."));

        foreach (var line in lines.Take(swiftTesting)) parser.Feed(line);
        Assert.Equal(TestStatus.Running, Get(parser, "testAddPasses").Status);
        Assert.Equal(TestStatus.Failed, Get(parser, "testAddFails").Status);

        foreach (var line in lines.Skip(swiftTesting)) parser.Feed(line);
        var passes = Get(parser, "testAddPasses");
        Assert.Equal(TestStatus.Passed, passes.Status);
        Assert.Null(passes.Duration);
        Assert.Equal("CalcXCTests", passes.Suite);
        // --parallel prints nothing for a skipped XCTest.
        Assert.Equal(TestStatus.Passed, Get(parser, "testSkipped").Status);
        Assert.Equal(2, Get(parser, "testTwoFailures").Failures.Count);
        Assert.Equal(TestFile("CalcXCTests.swift"), Get(parser, "testAddFails").Failures[0].File);

        var summary = parser.Summary;
        Assert.Equal(20, summary.Total);
        Assert.Equal(10, summary.PassedCount);
        Assert.Equal(9, summary.FailedCount);
        Assert.Equal(1, summary.SkippedCount);
        Assert.Equal(0, summary.RunningCount);
    }

    [Fact]
    public void Parallel_xctest_without_swift_testing_is_settled_by_complete()
    {
        var parser = NewParser();
        parser.Feed("[1/2] Testing CalcTests.CalcXCTests/testAddPasses");
        parser.Feed("[2/2] Testing CalcTests.CalcXCTests/testSkipped");
        Assert.Equal(2, parser.Summary.RunningCount);

        parser.Complete();

        Assert.All(parser.Results, r => Assert.Equal(TestStatus.Passed, r.Status));
        Assert.True(parser.Summary.Passed);
    }

    [Fact]
    public void Filter_on_a_suite_runs_only_swift_testing()
    {
        var parser = Parse(FilterSuite);

        Assert.Equal(new[] { "insideSuite()", "failsInsideSuite()", "deep()" }, parser.Results.Select(r => r.Name));
        Assert.All(parser.Results, r => Assert.Equal(TestFramework.SwiftTesting, r.Framework));
        Assert.Equal(TestStatus.Failed, Get(parser, "failsInsideSuite()").Status);
    }

    [Fact]
    public void Filter_matching_nothing_is_not_a_pass()
    {
        var summary = Parse(FilterNone).Summary;

        Assert.Equal(0, summary.Total);
        Assert.True(summary.BuildComplete);
        Assert.False(summary.BuildFailed);
        Assert.False(summary.Passed);
    }

    [Fact]
    public void All_passing_run_passes()
    {
        var parser = Parse(AllPass);

        Assert.Equal(new[] { "testAddPasses", "additionWorks()", "deep()" }, parser.Results.Select(r => r.Name));
        Assert.True(parser.Summary.Passed);
    }

    [Fact]
    public void Compile_error_is_a_build_failure()
    {
        var parser = Parse(BuildFailure);

        Assert.Empty(parser.Results);
        var summary = parser.Summary;
        Assert.True(summary.BuildFailed);
        Assert.False(summary.BuildComplete);
        Assert.False(summary.Passed);
    }

    [Fact]
    public void Verbose_output_gives_the_same_tests()
    {
        var parser = Parse(Verbose);

        Assert.Equal(20, parser.Summary.Total);
        Assert.Equal(TestStatus.Passed, Get(parser, "Display name test").Status); // "(aka 'namedTest()')" dropped
        Assert.Equal(TestStatus.Failed, Get(parser, "parameterized(n:)").Status);
        Assert.DoesNotContain(parser.Results, r => r.Name.Contains("argument"));
        Assert.Equal(
            new[] { "add(1, 1) == 3: Swift.Bool → false", "  add(1, 1): Swift.Int → 2", "  3: Swift.Int → 3" },
            Assert.Single(Get(parser, "expectFails()").Failures).Details);
    }

    // ------------------------------------------------------------------ crashes

    [Fact]
    public void Xctest_crash_fails_the_test_at_the_crashing_line()
    {
        var parser = Parse(XCTestCrash);

        var crashed = Get(parser, "testCrashes");
        Assert.Equal("CrashXCTests", crashed.Suite);
        Assert.Equal(TestStatus.Failed, crashed.Status);
        var failure = Assert.Single(crashed.Failures);
        Assert.Equal("Fatal error: Index out of range", failure.Message);
        Assert.Equal(TestFile("CrashTests.swift"), failure.File);
        Assert.Equal(10, failure.Line);
        Assert.Equal(23, failure.Column);

        // The crash ended XCTest; Swift Testing ran after it.
        Assert.DoesNotContain(parser.Results, r => r.Suite == "SlowXCTests");
        Assert.Equal(TestStatus.Passed, Get(parser, "additionWorks()").Status);
        Assert.Equal(TestStatus.Passed, Get(parser, "crashes()").Status);

        var summary = parser.Summary;
        Assert.True(summary.Crashed);
        Assert.Equal("Fatal error: Index out of range", summary.CrashMessage);
        Assert.Equal(0, summary.RunningCount);
        Assert.False(summary.Passed);
    }

    [Fact]
    public void Swift_testing_crash_is_found_in_the_backtrace()
    {
        var parser = Parse(SwiftTestingCrash);

        var crashed = Get(parser, "crashes()");
        Assert.Equal(TestStatus.Failed, crashed.Status);
        var failure = Assert.Single(crashed.Failures);
        Assert.Equal("Fatal error: Unexpectedly found nil while unwrapping an Optional value", failure.Message);
        Assert.Equal(TestFile("CrashTests.swift"), failure.File);
        Assert.Equal("CrashTests.swift:18:18", failure.Location);

        // Tests still running when the process died didn't finish.
        var deep = Get(parser, "deep()");
        Assert.Equal(TestStatus.Failed, deep.Status);
        Assert.StartsWith("Did not finish", Assert.Single(deep.Failures).Message);
        Assert.Equal(
            new[] { "Expectation failed: add(1, 1) == 3", "Did not finish: the test process crashed (signal 4)." },
            Get(parser, "expectFails()").Failures.Select(f => f.Message));

        // Tests that had ended keep their outcome.
        Assert.Equal(TestStatus.Passed, Get(parser, "additionWorks()").Status);
        Assert.Single(Get(parser, "failsInsideSuite()").Failures);
        Assert.Equal(TestStatus.Skipped, Get(parser, "disabledTest()").Status);

        var summary = parser.Summary;
        Assert.True(summary.Crashed);
        Assert.Equal(0, summary.RunningCount);
    }

    [Fact]
    public void Parallel_crash_is_reported_first_and_explained_later()
    {
        var parser = NewParser();
        var lines = Lines(ParallelCrash).ToList();
        var exit = lines.FindIndex(l => l.Contains("exited with unexpected signal code"));

        foreach (var line in lines.Take(exit + 1)) parser.Feed(line);
        var early = Get(parser, "testCrashes");
        Assert.Equal(TestStatus.Failed, early.Status);
        Assert.Equal("Crashed (signal 4).", Assert.Single(early.Failures).Message);
        Assert.Equal("A test process crashed (signal 4).", parser.Summary.CrashMessage);

        foreach (var line in lines.Skip(exit + 1)) parser.Feed(line);
        var failure = Assert.Single(Get(parser, "testCrashes").Failures);
        Assert.Equal("Fatal error: Index out of range", failure.Message);
        Assert.Equal("CrashTests.swift:10:23", failure.Location);
        Assert.Equal("Fatal error: Index out of range", parser.Summary.CrashMessage);
        Assert.Equal(TestStatus.Passed, Get(parser, "testSleeps").Status);
        Assert.Equal(TestStatus.Failed, Get(parser, "testDivideThrows").Status);
        Assert.Equal(0, parser.Summary.RunningCount);
    }

    // ------------------------------------------------------------------ the parser

    [Fact]
    public void Complete_fails_tests_that_did_not_finish()
    {
        var parser = NewParser();
        foreach (var line in Lines(Serial).TakeWhile(l => !l.StartsWith("Test Case 'CalcXCTests.testAddPasses' passed")))
            parser.Feed(line);
        Assert.Equal(TestStatus.Running, Get(parser, "testAddPasses").Status);
        Assert.False(parser.Summary.Passed);

        parser.Complete();

        var stopped = Get(parser, "testAddPasses");
        Assert.Equal(TestStatus.Failed, stopped.Status);
        Assert.Equal("Did not finish.", Assert.Single(stopped.Failures).Message);
        Assert.Equal(0, parser.Summary.RunningCount);
    }

    [Fact]
    public void Clear_forgets_the_run()
    {
        var parser = Parse(XCTestCrash);
        var version = parser.Version;

        parser.Clear();

        Assert.Empty(parser.Results);
        Assert.Equal(new TestRunSummary(), parser.Summary);
        Assert.True(parser.Version > version);
    }

    [Fact]
    public void Feed_is_thread_safe()
    {
        var parser = NewParser();

        Parallel.For(0, 2000, i =>
        {
            parser.Feed($"Test Case 'Suite{i % 7}.test{i}' started at 2026-12-10 10:35:21.544");
            parser.Feed($"/mnt/c/Users/user/Projects/Calc/Tests/CalcTests/T.swift:{i + 1}: error: Suite{i % 7}.test{i} : failed - {i}");
            parser.Feed($"Test Case 'Suite{i % 7}.test{i}' failed (0.001 seconds)");
        });

        var summary = parser.Summary;
        Assert.Equal(2000, summary.Total);
        Assert.Equal(2000, summary.FailedCount);
        Assert.All(parser.Results, r => Assert.Equal($"failed - {r.Name[4..]}", Assert.Single(r.Failures).Message));
    }

    [Fact]
    public void Swift_testing_file_names_are_found_in_the_package()
    {
        var dir = Directory.CreateTempSubdirectory("testparse");
        try
        {
            var calcTests = Directory.CreateDirectory(Path.Combine(dir.FullName, "Tests", "CalcTests")).FullName;
            var otherTests = Directory.CreateDirectory(Path.Combine(dir.FullName, "Tests", "OtherTests")).FullName;
            File.WriteAllText(Path.Combine(calcTests, "CalcSwiftTests.swift"), "");
            File.WriteAllText(Path.Combine(calcTests, "CrashTests.swift"), "");
            File.WriteAllText(Path.Combine(otherTests, "CrashTests.swift"), "");
            var parser = new TestOutputParser { BaseDir = dir.FullName };

            var result = parser.Feed("✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3");

            Assert.Equal(Path.Combine(calcTests, "CalcSwiftTests.swift"), Assert.Single(result!.Failures).File);
            // A file ID (module/file) picks the module's folder.
            Assert.Equal(Path.Combine(calcTests, "CrashTests.swift"), TestOutputParser.FindSourceFile(dir.FullName, "CalcTests/CrashTests.swift"));
            Assert.Equal(Path.Combine(otherTests, "CrashTests.swift"), TestOutputParser.FindSourceFile(dir.FullName, "OtherTests/CrashTests.swift"));
            Assert.Null(TestOutputParser.FindSourceFile(dir.FullName, "Swift/ContiguousArrayBuffer.swift"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ------------------------------------------------------------------ captured output

    // `swift test` (XCTest, then Swift Testing) with failing, throwing, skipped, parameterized and disabled tests.
    private const string Serial = """
        Building for debugging...
        [Computing dependencies]
        [Planning deferred tasks]
        [3 / 7] CalcTests-product
        [4 / 8] CalcTests-product
        [6 / 9] CalcTests-product
        [9 / 15] CalcTests-product
        [11 / 16] CalcTests-product
        [13 / 16] CalcTests-product
        [15 / 17] CalcTests-test-runner
        [17 / 19] CalcTests-test-runner
        [21 / 21] CalcTests-test-runner
        [23 / 23] CalcTests-test-runner
        Build complete! (3.67 secs)
        Test Suite 'All tests' started at 2026-12-10 10:37:41.520
        Test Suite 'Debug-linux-x86_64.xctest' started at 2026-12-10 10:37:41.525
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:41.525
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:37:41.525
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.001 seconds)
        Test Case 'CalcXCTests.testAddPasses' started at 2026-12-10 10:37:41.526
        Test Case 'CalcXCTests.testAddPasses' passed (0.0 seconds)
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:37:41.526
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.0 seconds)
        Test Case 'CalcXCTests.testSkipped' started at 2026-12-10 10:37:41.526
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:18: CalcXCTests.testSkipped : Test skipped - Needs a device
        Test Case 'CalcXCTests.testSkipped' skipped (0.0 seconds)
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:37:41.526
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.0 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:41.526
        	 Executed 5 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.001 (0.001) seconds
        Test Suite 'CrashXCTests' started at 2026-12-10 10:37:41.526
        Test Case 'CrashXCTests.testCrashes' started at 2026-12-10 10:37:41.526
        Test Case 'CrashXCTests.testCrashes' passed (0.0 seconds)
        Test Suite 'CrashXCTests' passed at 2026-12-10 10:37:41.526
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.0 (0.0) seconds
        Test Suite 'SlowXCTests' started at 2026-12-10 10:37:41.526
        Test Case 'SlowXCTests.testSleeps' started at 2026-12-10 10:37:41.526
        Test Case 'SlowXCTests.testSleeps' passed (0.2 seconds)
        Test Suite 'SlowXCTests' passed at 2026-12-10 10:37:41.727
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.2 (0.2) seconds
        Test Suite 'Debug-linux-x86_64.xctest' failed at 2026-12-10 10:37:41.727
        	 Executed 7 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.202 (0.202) seconds
        Test Suite 'All tests' failed at 2026-12-10 10:37:41.727
        	 Executed 7 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.202 (0.202) seconds
        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Test expectWithComment() started.
        ◇ Suite ArithmeticSuite started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test additionWorks() started.
        ◇ Test requireFails() started.
        ◇ Test expectFails() started.
        ◇ Test parameterized(n:) started.
        ◇ Test throwsError() started.
        ◇ Test crashes() started.
        ◇ Suite "Nested things" started.
        ◇ Test "Display name test" started.
        ◇ Test failsInsideSuite() started.
        ◇ Test knownIssue() started.
        ◇ Test insideSuite() started.
        ◇ Test case passing 1 argument n → 1 to parameterized(n:) started.
        ◇ Test deep() started.
        ◇ Test case passing 1 argument n → 3 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 2 to parameterized(n:) started.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test "Display name test" passed after 0.001 seconds.
        ✔ Test crashes() passed after 0.001 seconds.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✔ Test deep() passed after 0.001 seconds.
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✘ Test throwsError() failed after 0.001 seconds with 1 issue.
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3 → false
        ↳   n → 3
        ✘ Test expectWithComment() recorded an issue at CalcSwiftTests.swift:41:5: Expectation failed: add(2, 2) == 5
        ↳ math is hard
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test requireFails() recorded an issue at CalcSwiftTests.swift:13:21: Expectation failed: half(3)
        ↳ half(3) → nil
        ↳   3 → ()
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3 → false
        ↳   add(1, 1) → 2
        ━ Test knownIssue() passed after 0.001 seconds with 1 known issue.
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Test expectFails() failed after 0.001 seconds with 1 issue.
        ✘ Test expectWithComment() failed after 0.001 seconds with 1 issue.
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test requireFails() failed after 0.001 seconds with 1 issue.
        ✘ Test run with 13 tests in 2 suites failed after 0.001 seconds with 7 issues (including 1 known issue).
        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;

    // `swift test --parallel`: XCTest prints each test as it ends and only the output of the failed ones.
    private const string ParallelRun = """
        Building for debugging...
        [Computing dependencies]
        Build complete! (0.85 secs)
        [1/7] Testing CalcTests.CalcXCTests/testTwoFailures
        [2/7] Testing CalcTests.CalcXCTests/testAddPasses
        [3/7] Testing CalcTests.CalcXCTests/testDivideThrows
        [4/7] Testing CalcTests.CalcXCTests/testSkipped
        [5/7] Testing CalcTests.CrashXCTests/testCrashes
        [6/7] Testing CalcTests.CalcXCTests/testAddFails
        [7/7] Testing CalcTests.SlowXCTests/testSleeps
        Test Suite 'Selected tests' started at 2026-12-10 10:37:43.716
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:43.718
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:37:43.718
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.002 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:43.720
        	 Executed 1 test, with 2 failures (0 unexpected) in 0.002 (0.002) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:43.720
        	 Executed 1 test, with 2 failures (0 unexpected) in 0.002 (0.002) seconds

        Test Suite 'Selected tests' started at 2026-12-10 10:37:43.722
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:43.723
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:37:43.723
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.001 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:43.724
        	 Executed 1 test, with 1 failure (1 unexpected) in 0.001 (0.001) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:43.724
        	 Executed 1 test, with 1 failure (1 unexpected) in 0.001 (0.001) seconds

        Test Suite 'Selected tests' started at 2026-12-10 10:37:43.720
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:43.722
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:37:43.722
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.001 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:43.723
        	 Executed 1 test, with 1 failure (0 unexpected) in 0.001 (0.001) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:43.723
        	 Executed 1 test, with 1 failure (0 unexpected) in 0.001 (0.001) seconds

        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Suite ArithmeticSuite started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test additionWorks() started.
        ◇ Test crashes() started.
        ◇ Test parameterized(n:) started.
        ◇ Suite "Nested things" started.
        ◇ Test expectWithComment() started.
        ◇ Test knownIssue() started.
        ◇ Test insideSuite() started.
        ◇ Test throwsError() started.
        ◇ Test failsInsideSuite() started.
        ◇ Test "Display name test" started.
        ◇ Test case passing 1 argument n → 3 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 1 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 2 to parameterized(n:) started.
        ◇ Test deep() started.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test crashes() passed after 0.001 seconds.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ✔ Test "Display name test" passed after 0.001 seconds.
        ◇ Test expectFails() started.
        ✔ Test deep() passed after 0.001 seconds.
        ◇ Test requireFails() started.
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3 → false
        ↳   n → 3
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3 → false
        ↳   add(1, 1) → 2
        ✘ Test expectWithComment() recorded an issue at CalcSwiftTests.swift:41:5: Expectation failed: add(2, 2) == 5
        ↳ math is hard
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test throwsError() failed after 0.001 seconds with 1 issue.
        ✘ Test expectWithComment() failed after 0.001 seconds with 1 issue.
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Test expectFails() failed after 0.001 seconds with 1 issue.
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.
        ━ Test knownIssue() passed after 0.001 seconds with 1 known issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test requireFails() recorded an issue at CalcSwiftTests.swift:13:21: Expectation failed: half(3)
        ↳ half(3) → nil
        ↳   3 → ()
        ✘ Test requireFails() failed after 0.001 seconds with 1 issue.
        ✘ Test run with 13 tests in 2 suites failed after 0.001 seconds with 7 issues (including 1 known issue).
        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;

    // `swift test --filter ArithmeticSuite`: Swift Testing only.
    private const string FilterSuite = """
        Building for debugging...
        [Using on-disk description]
        Build complete! (0.71 secs)
        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Suite ArithmeticSuite started.
        ◇ Suite "Nested things" started.
        ◇ Test insideSuite() started.
        ◇ Test failsInsideSuite() started.
        ◇ Test deep() started.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ✔ Test deep() passed after 0.001 seconds.
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test run with 3 tests in 2 suites failed after 0.001 seconds with 1 issue.
        Note: Some test targets reported failures:
          - CalcTests (Swift Testing)
        """;

    // `swift test --filter NoSuchTest`.
    private const string FilterNone = """
        Building for debugging...
        [Computing dependencies]
        Build complete! (1.04 secs)
        warning: No matching test cases were run
        """;

    // `swift test --filter "testAddPasses|additionWorks|deep"`.
    private const string AllPass = """
        Building for debugging...
        [Computing dependencies]
        Build complete! (0.80 secs)
        Test Suite 'Selected tests' started at 2026-12-10 10:37:45.756
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:45.757
        Test Case 'CalcXCTests.testAddPasses' started at 2026-12-10 10:37:45.757
        Test Case 'CalcXCTests.testAddPasses' passed (0.001 seconds)
        Test Suite 'CalcXCTests' passed at 2026-12-10 10:37:45.758
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.001 (0.001) seconds
        Test Suite 'Selected tests' passed at 2026-12-10 10:37:45.758
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.001 (0.001) seconds
        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Suite ArithmeticSuite started.
        ◇ Test additionWorks() started.
        ◇ Suite "Nested things" started.
        ◇ Test deep() started.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test deep() passed after 0.001 seconds.
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✔ Suite ArithmeticSuite passed after 0.001 seconds.
        ✔ Test run with 2 tests in 2 suites passed after 0.001 seconds.
        """;

    // `swift test` with a type error in a test file.
    private const string BuildFailure = """
        Building for debugging...
        [Constructing description]
        [Planning deferred tasks]
        [6 / 48]
        [27 / 49] Calc
        [29 / 51] Calc
        [35 / 52] CalcTests-product
        [40 / 57] Calc
        [43 / 58] Calc
        [43 / 58] CalcTests-product
        error: SwiftCompile normal x86_64 /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcSwiftTests.swift failed with a nonzero exit code. Command line:     cd /mnt/c/Users/user/Projects
            builtin-SwiftPerFileCompile CalcSwiftTests.swift
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcSwiftTests.swift:5:20: error: cannot convert value of type 'String' to expected argument type 'Int'
         3 |
         4 | @Test func additionWorks() {
         5 |     #expect(add(1, "2") == 3)
           |                    `- error: cannot convert value of type 'String' to expected argument type 'Int'
         6 | }
         7 |
        Failed frontend command:
        /root/.local/share/swiftly/toolchains/6.4.3/usr/bin/swift-frontend -frontend -c /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/DerivedSources/test_anchor.swift -primary-file /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcSwiftTests.swift /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CrashTests.swift -emit-dependencies-path /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.d -emit-const-values-path /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.swiftconstvalues -emit-reference-dependencies-path /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.swiftdeps -serialize-diagnostics-path /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.dia -target x86_64-unknown-linux-gnu -disable-objc-interop -I /mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64 -module-cache-path /mnt/c/Users/user/Projects/Calc/.build/out/ModuleCache.noindex -no-color-diagnostics -Xcc -fno-color-diagnostics -enable-testing -g -debug-info-format\=dwarf -dwarf-version\=4 -swift-version 6 -Onone -D SWIFT_PACKAGE -D DEBUG -D Xcode -serialize-debugging-options -enable-experimental-feature DebugDescriptionMacro -empty-abi-descriptor -external-plugin-path /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/host/plugins/testing\#/root/.local/share/swiftly/toolchains/6.4.3/usr/bin/swift-plugin-server -validate-clang-modules-once -clang-build-session-file /mnt/c/Users/user/Projects/Calc/.build/out/ModuleCache.noindex/Session.modulevalidation -Xcc -working-directory -Xcc /mnt/c/Users/user/Projects -enable-anonymous-context-mangled-names -file-compilation-dir /mnt/c/Users/user/Projects -Xcc -fno-omit-frame-pointer -Xcc -D_LIBCPP_HARDENING_MODE\=_LIBCPP_HARDENING_MODE_DEBUG -Xcc -fmodules-prune-interval\=86400 -Xcc -fmodules-prune-after\=345600 -Xcc -I/mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/include -Xcc -I/mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/DerivedSources-normal/x86_64 -Xcc -I/mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/DerivedSources/x86_64 -Xcc -I/mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/DerivedSources -Xcc -DSWIFT_PACKAGE -Xcc -DDEBUG\=1 -no-auto-bridging-header-chaining -module-name CalcTests -package-name Calc -const-gather-protocols-file /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcTests_const_extract_protocols.json -in-process-plugin-server-path /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/host/libSwiftInProcPluginServer.so -plugin-path /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/host/plugins -plugin-path /root/.local/share/swiftly/toolchains/6.4.3/usr/local/lib/swift/host/plugins -parse-as-library -o /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.o -index-unit-output-path /Calc.build/Debug-linux-x86_64/CalcTests-p.build/Objects-normal/x86_64/CalcSwiftTests.o -index-store-path /mnt/c/Users/user/Projects/Calc/.build/out -index-system-modules
        error: Build failed
        error: fatalError
        """;

    // `swift test` where an XCTest indexes past the end of an array (other threads and registers removed).
    private const string XCTestCrash = """
        Building for debugging...
        [Provisioning 1 / 4]
        Build complete! (0.78 secs)
        Test Suite 'All tests' started at 2026-12-10 10:37:47.809
        Test Suite 'Debug-linux-x86_64.xctest' started at 2026-12-10 10:37:47.810
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:47.810
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:37:47.810
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.001 seconds)
        Test Case 'CalcXCTests.testAddPasses' started at 2026-12-10 10:37:47.811
        Test Case 'CalcXCTests.testAddPasses' passed (0.101 seconds)
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:37:47.911
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.0 seconds)
        Test Case 'CalcXCTests.testSkipped' started at 2026-12-10 10:37:47.912
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:18: CalcXCTests.testSkipped : Test skipped - Needs a device
        Test Case 'CalcXCTests.testSkipped' skipped (0.0 seconds)
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:37:47.912
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.0 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:47.912
        	 Executed 5 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.102 (0.102) seconds
        Test Suite 'CrashXCTests' started at 2026-12-10 10:37:47.912
        Test Case 'CrashXCTests.testCrashes' started at 2026-12-10 10:37:47.912
        Swift/ContiguousArrayBuffer.swift:695: Fatal error: Index out of range

        *** Signal 4: Backtracing from 0x72b4dcb7327f... done ***

        *** Program crashed: Illegal instruction at 0x000072b4dcb7327f ***

        Platform: x86_64 Linux (Ubuntu 24.04.1 LTS)

        Thread 0 "CalcTests-test-" crashed:

        0               0x000072b4dcb7327f closure #1 in closure #1 in _assertionFailure(_:_:file:line:flags:) + 623 in libswiftCore.so
        1 [ra]          0x000072b4dcd0b3cc _assertionFailure(_:_:file:line:flags:) + 283 in libswiftCore.so
        2 [ra]          0x000072b4dd28e4b5 specialized Array.subscript.getter + 84 in libswiftSwiftOnoneSupport.so
        3 [ra]          0x000072b4dd2b90e4 CrashXCTests.testCrashes() + 499 in CalcTests.so at /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CrashTests.swift:10:23
        4 [ra] [system] 0x0000567077747a8b implicit closure #12 in implicit closure #11 in __allDiscoveredTests() + 26 in CalcTests-test-runner at /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-test-runner.build/DerivedSources/test_entry_point.swift
        5 [ra] [thunk]  0x0000567077747b6c thunk for @escaping @callee_guaranteed () -> () + 11 in CalcTests-test-runner at //<compiler-generated>

        Images (20 omitted):

        0x0000567077745000–0x0000567077749c08 7f243d04ad8096fff15c5f8303a9293d6134c76e CalcTests-test-runner        /mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests-test-runner
        0x000072b4db000000–0x000072b4db1afcb9 36332baa6d9a6dea0fc8a69c4fabb902da2741ed libc.so.6                    /usr/lib/x86_64-linux-gnu/libc.so.6
        0x000072b4dca00000–0x000072b4dcfdb5f8 56f61e05e6f135410fb2bd04d992d38eecacbf69 libswiftCore.so              /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswiftCore.so
        0x000072b4dd122000–0x000072b4dd16a0d0 3874d40e3b354035874e842e883228a08cf5d450 libdispatch.so               /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libdispatch.so
        0x000072b4dd263000–0x000072b4dd2a2b98 c24dcfc9f4ef6c11e778fc781e39bb6a0d7e26b1 libswiftSwiftOnoneSupport.so /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswiftSwiftOnoneSupport.so
        0x000072b4dd2a7000–0x000072b4dd2bdae0 7182dd641b90c9066b3a83035c318e1999fae151 CalcTests.so                 /mnt/c/Users/user/Projects/error: Process '/mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests-test-runner' exited with unexpected signal code 4
        Calc/.build/out/Products/Debug-linux-x86_64/CalcTests.so

        Backtrace took 0.04s

        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Test requireFails() started.
        ◇ Suite ArithmeticSuite started.
        ◇ Test additionWorks() started.
        ◇ Test crashes() started.
        ◇ Test expectWithComment() started.
        ◇ Test parameterized(n:) started.
        ◇ Test expectFails() started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test failsInsideSuite() started.
        ◇ Test throwsError() started.
        ◇ Test "Display name test" started.
        ◇ Suite "Nested things" started.
        ◇ Test knownIssue() started.
        ◇ Test case passing 1 argument n → 2 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 1 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 3 to parameterized(n:) started.
        ◇ Test insideSuite() started.
        ✔ Test crashes() passed after 0.001 seconds.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ◇ Test deep() started.
        ✔ Test "Display name test" passed after 0.001 seconds.
        ✔ Test deep() passed after 0.001 seconds.
        ✘ Test requireFails() recorded an issue at CalcSwiftTests.swift:13:21: Expectation failed: half(3)
        ↳ half(3) → nil
        ↳   3 → ()
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ✘ Test expectWithComment() recorded an issue at CalcSwiftTests.swift:41:5: Expectation failed: add(2, 2) == 5
        ↳ math is hard
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3 → false
        ↳   add(1, 1) → 2
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3 → false
        ↳   n → 3
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✘ Test expectFails() failed after 0.001 seconds with 1 issue.
        ✘ Test expectWithComment() failed after 0.001 seconds with 1 issue.
        ✘ Test requireFails() failed after 0.001 seconds with 1 issue.
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.
        ━ Test knownIssue() passed after 0.001 seconds with 1 known issue.
        ✘ Test throwsError() failed after 0.001 seconds with 1 issue.
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test run with 13 tests in 2 suites failed after 0.001 seconds with 7 issues (including 1 known issue).
        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;

    // `swift test --skip CrashXCTests` where a Swift Testing test force-unwraps nil (other threads and registers removed).
    private const string SwiftTestingCrash = """
        Building for debugging...
        [Computing dependencies]
        Build complete! (0.79 secs)
        Test Suite 'Selected tests' started at 2026-12-10 10:37:50.328
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:50.329
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:37:50.329
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.001 seconds)
        Test Case 'CalcXCTests.testAddPasses' started at 2026-12-10 10:37:50.330
        Test Case 'CalcXCTests.testAddPasses' passed (0.0 seconds)
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:37:50.330
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.0 seconds)
        Test Case 'CalcXCTests.testSkipped' started at 2026-12-10 10:37:50.331
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:18: CalcXCTests.testSkipped : Test skipped - Needs a device
        Test Case 'CalcXCTests.testSkipped' skipped (0.0 seconds)
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:37:50.331
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.0 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:50.331
        	 Executed 5 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.001 (0.001) seconds
        Test Suite 'SlowXCTests' started at 2026-12-10 10:37:50.331
        Test Case 'SlowXCTests.testSleeps' started at 2026-12-10 10:37:50.331
        Test Case 'SlowXCTests.testSleeps' passed (0.201 seconds)
        Test Suite 'SlowXCTests' passed at 2026-12-10 10:37:50.531
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.201 (0.201) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:50.531
        	 Executed 6 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.202 (0.202) seconds
        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Test "Display name test" started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test crashes() started.
        ◇ Test requireFails() started.
        ◇ Suite ArithmeticSuite started.
        ◇ Test expectFails() started.
        ◇ Test expectWithComment() started.
        ◇ Test additionWorks() started.
        ◇ Suite "Nested things" started.
        ◇ Test knownIssue() started.
        ◇ Test throwsError() started.
        ◇ Test parameterized(n:) started.
        ◇ Test insideSuite() started.
        CalcTests/CrashTests.swift:18: Fatal error: Unexpectedly found nil while unwrapping an Optional value
        ◇ Test failsInsideSuite() started.
        ◇ Test case passing 1 argument n → 1 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 3 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 2 to parameterized(n:) started.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test "Display name test" passed after 0.001 seconds.
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✔ Test insideSuite() passed after 0.001 seconds.
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3 → false
        ↳   n → 3
        ◇ Test deep() started.
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3 → false
        ↳   add(1, 1) → 2
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        swift-runtime: failed to suspend thread 17422 retrying...
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.

        *** Signal 4: Backtracing from 0x77a714f7327f... done ***

        *** Program crashed: Illegal instruction at 0x000077a714f7327f ***

        Platform: x86_64 Linux (Ubuntu 24.04.1 LTS)

        Thread 8 "DispatchWorker" crashed:

         0                  0x000077a714f7327f closure #1 in closure #1 in _assertionFailure(_:_:file:line:flags:) + 623 in libswiftCore.so
         1 [ra]             0x000077a71510b3cc _assertionFailure(_:_:file:line:flags:) + 283 in libswiftCore.so
         2 [ra]             0x000077a7157154d3 crashes() + 546 in CalcTests.so at /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CrashTests.swift:18:18
         3 [ra]             0x000077a715714a01 $s9CalcTests7crashes4TestfMp_7__localfMu_ #1 @Sendable (_:) in $s9CalcTests7crashes4TestfMp_16a9891500f1320d5bfMu_@Sendable () + 32 in CalcTests.so at /tmp/swift-generated-sources/@__swiftmacro_9CalcTests7crashes4TestfMp_.swift:4:100
         4 [async]          0x000077a715714820 $s9CalcTests7crashes4TestfMp_16a9891500f1320d5bfMu_@Sendable () in CalcTests.so at /tmp/swift-generated-sources/@__swiftmacro_9CalcTests7crashes4TestfMp_.swift:6
         5 [async]          0x000077a713b556c0 specialized static Runner._applyScopingTraits(for:testCase:_:) in libTesting.so
         6 [async]          0x000077a713b57280 specialized closure #1 in closure #1 in closure #1 in static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
         7 [async]          0x000077a713b48a60 closure #1 in closure #1 in static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
         8 [async] [thunk]  0x000077a713b58380 partial apply for closure #1 in closure #1 in static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
         9 [async]          0x000077a713b07b00 specialized static Issue.withErrorRecording(at:configuration:isolation:_:) in libTesting.so
        10 [async]          0x000077a713b485b0 closure #1 in static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
        11 [async] [thunk]  0x000077a713b58370 partial apply for closure #1 in static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
        12 [async]          0x000077a713b337c0 specialized closure #1 in TestCancellable.withCancellationHandling<A>(_:) in libTesting.so
        13 [async]          0x000077a713b335c0 specialized TestCancellable.withCancellationHandling<A>(_:) in libTesting.so
        14 [async]          0x000077a713b3e450 specialized static Test.Case.withCurrent<A>(_:perform:) in libTesting.so
        15 [async]          0x000077a713b481b0 static Runner._runSingleTestCaseIteration(_:within:) in libTesting.so
        16 [async]          0x000077a713b56c70 specialized static Runner._runTestCase(_:within:in:) in libTesting.so
        17 [async]          0x000077a713b47bf0 closure #4 in static Runner._runTestCases<A>(_:within:context:) in libTesting.so
        18 [async] [thunk]  0x000077a713b584c0 partial apply for closure #4 in static Runner._runTestCases<A>(_:within:context:) in libTesting.so
        19 [async] [thunk]  0x000077a713b58480 thunk for @escaping @callee_guaranteed @Sendable @async (@unowned Int, @in_guaranteed Test.Case) -> () in libTesting.so
        20 [async] [thunk]  0x000077a713b58350 partial apply for thunk for @escaping @callee_guaranteed @Sendable @async (@unowned Int, @in_guaranteed Test.Case) -> () in libTesting.so
        21 [async]          0x000077a713b53fd0 specialized closure #1 in closure #1 in static Runner._forEach<A, B>(in:namingTasksWith:_:) in libTesting.so
        22 [async] [thunk]  0x000077a713b58360 partial apply for specialized closure #1 in closure #1 in static Runner._forEach<A, B>(in:namingTasksWith:_:) in libTesting.so
        23 [async] [system] 0x000077a71566a090 completeTaskWithClosure(swift::AsyncContext*, swift::SwiftError*) in libswift_Concurrency.so

        Images (20 omitted):

        0x000077a713600000–0x000077a7137afcb9 36332baa6d9a6dea0fc8a69c4fabb902da2741ed libc.so.6               /usr/lib/x86_64-linux-gnu/libc.so.6
        0x000077a713a00000–0x000077a713be8a98 86bbf7e6fc3e26a6a62fcf8a3a9cb0a46297d56a libTesting.so           /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libTesting.so
        0x000077a714c92000–0x000077a714cda0d0 3874d40e3b354035874e842e883228a08cf5d450 libdispatch.so          /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libdispatch.so
        0x000077a714e00000–0x000077a7153db5f8 56f61e05e6f135410fb2bd04d992d38eecacbf69 libswiftCore.so         /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswiftCore.so
        0x000077a7155f3000–0x000077a715687320 e8d6550888368ef0b9598b740a19bb68b10b96b6 libswift_Concurrency.so /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswift_Concurrency.so
        0x000077a715703000–0x000077a715719ae0 7182dd641b90c9066b3a83035c318e1999fae151 CalcTests.so            /mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests.so

        Backtracerror: Process '/mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests-test-runner --skip CrashXCTests --testing-library swift-testing' exited with unexpected signal code 4
        e took 0.05s

        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;

    // `swift test --parallel` with the crashing XCTest (other threads and registers removed).
    private const string ParallelCrash = """
        Building for debugging...
        [Provisioning 2 / 4]
        Build complete! (0.78 secs)
        [1/7] Testing CalcTests.CalcXCTests/testTwoFailures
        [2/7] Testing CalcTests.CalcXCTests/testAddPasses
        error: Process '/mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests-test-runner CalcTests.CrashXCTests/testCrashes' exited with unexpected signal code 4
        [3/7] Testing CalcTests.CalcXCTests/testDivideThrows
        [4/7] Testing CalcTests.CrashXCTests/testCrashes
        [5/7] Testing CalcTests.CalcXCTests/testAddFails
        [6/7] Testing CalcTests.SlowXCTests/testSleeps
        [7/7] Testing CalcTests.CalcXCTests/testSkipped
        Test Suite 'Selected tests' started at 2026-12-10 10:37:53.061
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:53.062
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:37:53.062
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.001 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:53.064
        	 Executed 1 test, with 2 failures (0 unexpected) in 0.001 (0.001) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:53.064
        	 Executed 1 test, with 2 failures (0 unexpected) in 0.001 (0.001) seconds

        Test Suite 'Selected tests' started at 2026-12-10 10:37:53.060
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:53.062
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:37:53.062
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.001 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:53.063
        	 Executed 1 test, with 1 failure (1 unexpected) in 0.001 (0.001) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:53.063
        	 Executed 1 test, with 1 failure (1 unexpected) in 0.001 (0.001) seconds

        Test Suite 'Selected tests' started at 2026-12-10 10:37:53.061
        Test Suite 'CrashXCTests' started at 2026-12-10 10:37:53.062
        Test Case 'CrashXCTests.testCrashes' started at 2026-12-10 10:37:53.062
        Swift/ContiguousArrayBuffer.swift:695: Fatal error: Index out of range

        *** Signal 4: Backtracing from 0x7c55a9b7327f... done ***

        *** Program crashed: Illegal instruction at 0x00007c55a9b7327f ***

        Platform: x86_64 Linux (Ubuntu 24.04.1 LTS)

        Thread 0 "CalcTests-test-" crashed:

        0               0x00007c55a9b7327f closure #1 in closure #1 in _assertionFailure(_:_:file:line:flags:) + 623 in libswiftCore.so
        1 [ra]          0x00007c55a9d0b3cc _assertionFailure(_:_:file:line:flags:) + 283 in libswiftCore.so
        2 [ra]          0x00007c55aa1b64b5 specialized Array.subscript.getter + 84 in libswiftSwiftOnoneSupport.so
        3 [ra]          0x00007c55aa1e10e4 CrashXCTests.testCrashes() + 499 in CalcTests.so at /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CrashTests.swift:10:23
        4 [ra] [system] 0x0000620184f84a8b implicit closure #12 in implicit closure #11 in __allDiscoveredTests() + 26 in CalcTests-test-runner at /mnt/c/Users/user/Projects/Calc/.build/out/Intermediates.noindex/Calc.build/Debug-linux-x86_64/CalcTests-test-runner.build/DerivedSources/test_entry_point.swift
        5 [ra] [thunk]  0x0000620184f84b6c thunk for @escaping @callee_guaranteed () -> () + 11 in CalcTests-test-runner at //<compiler-generated>

        Images (20 omitted):

        0x0000620184f82000–0x0000620184f86c08 7f243d04ad8096fff15c5f8303a9293d6134c76e CalcTests-test-runner        /mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests-test-runner
        0x00007c55a8000000–0x00007c55a81afcb9 36332baa6d9a6dea0fc8a69c4fabb902da2741ed libc.so.6                    /usr/lib/x86_64-linux-gnu/libc.so.6
        0x00007c55a972e000–0x00007c55a97760d0 3874d40e3b354035874e842e883228a08cf5d450 libdispatch.so               /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libdispatch.so
        0x00007c55a9a00000–0x00007c55a9fdb5f8 56f61e05e6f135410fb2bd04d992d38eecacbf69 libswiftCore.so              /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswiftCore.so
        0x00007c55aa18b000–0x00007c55aa1cab98 c24dcfc9f4ef6c11e778fc781e39bb6a0d7e26b1 libswiftSwiftOnoneSupport.so /root/.local/share/swiftly/toolchains/6.4.3/usr/lib/swift/linux/libswiftSwiftOnoneSupport.so
        0x00007c55aa1cf000–0x00007c55aa1e5ae0 7182dd641b90c9066b3a83035c318e1999fae151 CalcTests.so                 /mnt/c/Users/user/Projects/Calc/.build/out/Products/Debug-linux-x86_64/CalcTests.so

        Backtrace took 0.03s


        Test Suite 'Selected tests' started at 2026-12-10 10:37:53.061
        Test Suite 'CalcXCTests' started at 2026-12-10 10:37:53.062
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:37:53.062
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.002 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:37:53.064
        	 Executed 1 test, with 1 failure (0 unexpected) in 0.002 (0.002) seconds
        Test Suite 'Selected tests' failed at 2026-12-10 10:37:53.064
        	 Executed 1 test, with 1 failure (0 unexpected) in 0.002 (0.002) seconds

        ◇ Test run started.
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ◇ Test crashes() started.
        ◇ Test knownIssue() started.
        ◇ Test throwsError() started.
        ◇ Test parameterized(n:) started.
        ◇ Suite ArithmeticSuite started.
        ◇ Test expectWithComment() started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test requireFails() started.
        ◇ Suite "Nested things" started.
        ◇ Test "Display name test" started.
        ◇ Test expectFails() started.
        ◇ Test additionWorks() started.
        ◇ Test failsInsideSuite() started.
        ◇ Test case passing 1 argument n → 2 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 1 to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 3 to parameterized(n:) started.
        ◇ Test insideSuite() started.
        ◇ Test deep() started.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ✔ Test crashes() passed after 0.001 seconds.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test "Display name test" passed after 0.001 seconds.
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✔ Test deep() passed after 0.001 seconds.
        ✘ Test throwsError() failed after 0.001 seconds with 1 issue.
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3 → false
        ↳   add(1, 1) → 2
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7 → false
        ↳   add(3, 3) → 6
        ✔ Suite "Nested things" passed after 0.001 seconds.
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3 → false
        ↳   n → 3
        ✘ Test expectWithComment() recorded an issue at CalcSwiftTests.swift:41:5: Expectation failed: add(2, 2) == 5
        ↳ math is hard
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5 → false
        ↳   add(2, 2) → 4
        ✘ Test requireFails() recorded an issue at CalcSwiftTests.swift:13:21: Expectation failed: half(3)
        ↳ half(3) → nil
        ↳   3 → ()
        ✘ Test expectWithComment() failed after 0.001 seconds with 1 issue.
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Test expectFails() failed after 0.001 seconds with 1 issue.
        ━ Test knownIssue() passed after 0.001 seconds with 1 known issue.
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.
        ✘ Test requireFails() failed after 0.001 seconds with 1 issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test run with 13 tests in 2 suites failed after 0.001 seconds with 7 issues (including 1 known issue).
        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;

    // `swift test --verbose`, from the end of the (very long) build log.
    private const string Verbose = """
        Build complete! (0.75 secs)
        Test Suite 'All tests' started at 2026-12-10 10:41:23.420
        Test Suite 'Debug-linux-x86_64.xctest' started at 2026-12-10 10:41:23.424
        Test Suite 'CalcXCTests' started at 2026-12-10 10:41:23.424
        Test Case 'CalcXCTests.testAddFails' started at 2026-12-10 10:41:23.424
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:10: error: CalcXCTests.testAddFails : XCTAssertEqual failed: ("4") is not equal to ("5") - two plus two
        Test Case 'CalcXCTests.testAddFails' failed (0.002 seconds)
        Test Case 'CalcXCTests.testAddPasses' started at 2026-12-10 10:41:23.425
        Test Case 'CalcXCTests.testAddPasses' passed (0.001 seconds)
        Test Case 'CalcXCTests.testDivideThrows' started at 2026-12-10 10:41:23.426
        <EXPR>:0: error: CalcXCTests.testDivideThrows : threw error "divisionByZero"
        Test Case 'CalcXCTests.testDivideThrows' failed (0.0 seconds)
        Test Case 'CalcXCTests.testSkipped' started at 2026-12-10 10:41:23.426
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:18: CalcXCTests.testSkipped : Test skipped - Needs a device
        Test Case 'CalcXCTests.testSkipped' skipped (0.0 seconds)
        Test Case 'CalcXCTests.testTwoFailures' started at 2026-12-10 10:41:23.426
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:22: error: CalcXCTests.testTwoFailures : XCTAssertTrue failed -
        /mnt/c/Users/user/Projects/Calc/Tests/CalcTests/CalcXCTests.swift:23: error: CalcXCTests.testTwoFailures : failed - Something went wrong
        Test Case 'CalcXCTests.testTwoFailures' failed (0.0 seconds)
        Test Suite 'CalcXCTests' failed at 2026-12-10 10:41:23.427
        	 Executed 5 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.003 (0.003) seconds
        Test Suite 'CrashXCTests' started at 2026-12-10 10:41:23.427
        Test Case 'CrashXCTests.testCrashes' started at 2026-12-10 10:41:23.427
        Test Case 'CrashXCTests.testCrashes' passed (0.001 seconds)
        Test Suite 'CrashXCTests' passed at 2026-12-10 10:41:23.427
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.001 (0.001) seconds
        Test Suite 'SlowXCTests' started at 2026-12-10 10:41:23.427
        Test Case 'SlowXCTests.testSleeps' started at 2026-12-10 10:41:23.427
        Test Case 'SlowXCTests.testSleeps' passed (0.2 seconds)
        Test Suite 'SlowXCTests' passed at 2026-12-10 10:41:23.628
        	 Executed 1 test, with 0 failures (0 unexpected) in 0.2 (0.2) seconds
        Test Suite 'Debug-linux-x86_64.xctest' failed at 2026-12-10 10:41:23.628
        	 Executed 7 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.204 (0.204) seconds
        Test Suite 'All tests' failed at 2026-12-10 10:41:23.628
        	 Executed 7 tests, with 1 test skipped and 4 failures (1 unexpected) in 0.204 (0.204) seconds
        ◇ Test run started.
        ↳ Swift Standard Library Version: 6.4
        ↳ Swift Compiler Version: 6.4
        ↳ GNU C Library Version: 2.39
        ↳ Testing Library Version: 6.4.3 (ba0861fb203553c)
        ↳ Target Platform: x86_64-unknown-linux-gnu
        ↳ OS Version: 6.18.33.2-microsoft-standard-WSL2 (#1 SMP PREEMPT_DYNAMIC Thu Jun 18 21:54:43 UTC 2026)
        ◇ Test expectWithComment() started.
        ◇ Test throwsError() started.
        ◇ Test crashes() started.
        ◇ Test requireFails() started.
        ◇ Suite ArithmeticSuite started.
        ◇ Test expectFails() started.
        ◇ Test "Display name test" (aka 'namedTest()') started.
        ◇ Test additionWorks() started.
        ◇ Test parameterized(n:) started.
        ➜ Test disabledTest() skipped: "Not ready yet"
        ◇ Test knownIssue() started.
        ◇ Suite "Nested things" (aka 'Nested') started.
        ◇ Test insideSuite() started.
        ◇ Test case passing 1 argument n → 1 (Swift.Int) to parameterized(n:) started.
        ◇ Test failsInsideSuite() started.
        ◇ Test case passing 1 argument n → 2 (Swift.Int) to parameterized(n:) started.
        ◇ Test case passing 1 argument n → 3 (Swift.Int) to parameterized(n:) started.
        ✔ Test additionWorks() passed after 0.001 seconds.
        ✔ Test case passing 1 argument n → 1 (Swift.Int) to parameterized(n:) passed after 0.001 seconds.
        ✘ Test throwsError() recorded an issue at CalcSwiftTests.swift:26:2: Caught error: .divisionByZero
        ✔ Test case passing 1 argument n → 2 (Swift.Int) to parameterized(n:) passed after 0.001 seconds.
        ✔ Test crashes() passed after 0.001 seconds.
        ✔ Test "Display name test" (aka 'namedTest()') passed after 0.001 seconds.
        ✘ Test throwsError() failed after 0.001 seconds with 1 issue.
        ✔ Test insideSuite() passed after 0.001 seconds.
        ◇ Test deep() started.
        ✘ Test parameterized(n:) recorded an issue with 1 argument n → 3 at CalcSwiftTests.swift:23:5: Expectation failed: n < 3
        ↳ n < 3: Swift.Bool → false
        ↳   n: Swift.Int → 3
        ↳   3: Swift.Int → 3
        ✘ Test expectWithComment() recorded an issue at CalcSwiftTests.swift:41:5: Expectation failed: add(2, 2) == 5
        ↳ math is hard
        ↳ add(2, 2) == 5: Swift.Bool → false
        ↳   add(2, 2): Swift.Int → 4
        ↳   5: Swift.Int → 5
        ✘ Test expectFails() recorded an issue at CalcSwiftTests.swift:9:5: Expectation failed: add(1, 1) == 3
        ↳ add(1, 1) == 3: Swift.Bool → false
        ↳   add(1, 1): Swift.Int → 2
        ↳   3: Swift.Int → 3
        ✘ Test failsInsideSuite() recorded an issue at CalcSwiftTests.swift:50:9: Expectation failed: add(3, 3) == 7
        ↳ add(3, 3) == 7: Swift.Bool → false
        ↳   add(3, 3): Swift.Int → 6
        ↳   7: Swift.Int → 7
        ✘ Test case passing 1 argument n → 3 (Swift.Int) to parameterized(n:) failed after 0.001 seconds with 1 issue.
        ━ Test knownIssue() recorded a known issue at CalcSwiftTests.swift:36:9: Expectation failed: add(2, 2) == 5
        ↳ add(2, 2) == 5: Swift.Bool → false
        ↳   add(2, 2): Swift.Int → 4
        ↳   5: Swift.Int → 5
        ✘ Test requireFails() recorded an issue at CalcSwiftTests.swift:13:21: Expectation failed: half(3)
        ↳ half(3): Swift.Optional<Swift.Int> → nil
        ↳   3: () → ()
        ✘ Test expectWithComment() failed after 0.001 seconds with 1 issue.
        ✔ Test deep() passed after 0.001 seconds.
        ✘ Test expectFails() failed after 0.001 seconds with 1 issue.
        ✘ Test failsInsideSuite() failed after 0.001 seconds with 1 issue.
        ✘ Test parameterized(n:) with 3 test cases failed after 0.001 seconds with 1 issue.
        ✔ Suite "Nested things" (aka 'Nested') passed after 0.001 seconds.
        ━ Test knownIssue() passed after 0.001 seconds with 1 known issue.
        ✘ Test requireFails() failed after 0.001 seconds with 1 issue.
        ✘ Suite ArithmeticSuite failed after 0.001 seconds with 1 issue.
        ✘ Test run with 13 tests in 2 suites failed after 0.001 seconds with 7 issues (including 1 known issue).
        Note: Some test targets reported failures:
          - CalcTests (XCTest)
          - CalcTests (Swift Testing)
        """;
}
