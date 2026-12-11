# Agent commands Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let an AI agent create, launch with one-shot options, see, touch and read an iOS app (console, log, crashes) through `iOSDevSetup.exe`, without a person at the window.

**Architecture:** Every new command goes over the existing named pipe to the running window, which does the work with what it already owns (screen server, console launcher, log stream, crash parser). The client parses and validates the whole command line with pure code in `Services/Parsing` (exit 2 before anything starts) and sends the parsed request as one JSON line; the window dispatches it. Pure logic (parsing, geometry, HID text, launch-option strings, output formatting, init rules) lives in `Services/Parsing` with xUnit tests; window code stays thin.

**Tech Stack:** C# / .NET 10, WinUI 3, xUnit; bash + pymobiledevice3 in WSL (existing scripts); HTTP to pymobiledevice3's `serve-web` on 127.0.0.1.

**Spec:** `docs/design/2026-12-11-agent-commands.md` (read its "Spike results" and "Shared resources and busy rules" sections: they are binding).

## Global Constraints

- Exit codes, unchanged table: 0 ok, 1 failed, 2 bad call (or didn't start: not a project, unsaved files), 3 window didn't start, 4 busy, 5 didn't run (output says why).
- Busy rule: only `build`, `run`, `test`, `ipa`, `clean`, `launch`, `new`, `init` are one at a time (exit 4). `screenshot`, `tap`, `swipe`, `type`, `press`, `log`, `crashes` run at any time. `stop` never refused.
- Commands that don't build never switch the window's open project.
- Nothing changes saved settings or Run options; one-shot `--arg/--env/--managed-config` replace **all** saved Run options for that launch.
- Every following command ends by itself: app quit, `--until <text>`, or `--for <duration>`; default **60 s** for `--console`, **10 s** for `log` when it has to start a stream. Durations: `30s`, `2m`, `1500ms`.
- Screenshots default to `<project>\xtool\screenshots\<yyyyMMdd-HHmmss>.png`; result line `Screenshot: <path> (<w> × <h> px, portrait|landscape)`.
- Touch: positions are pixels of this device's last screenshot; rotation from `GET /codec` `display.rotation`, normalised `((r % 360) + 360) % 360`; key press/release with **30 ms** pauses; swipe points every 16 ms, default `--ms 300`; iOS 27+ only, else exit 5.
- `new`/`init` require `--bundle-id`; `com.example.*` refused like the dialog.
- `--help` ≤ **100** lines of ≤ 100 characters; `DocsTests` checks every command and option appears in the help and in `docs/cli.md`.
- Logic in `Services/Parsing` with tests; WSL via `Wsl.RunAsync`, values via `Wsl.Quote`; no personal data in tests/docs/commits.
- Device checks use **one** scratch app (`AgentProbe`, bundle ID `com.<your team prefix>.agentprobe`, built from a sample in the scratchpad, never committed): free Apple IDs may register only a few app IDs a week. It prints a line per second, its arguments and environment at start, logs with `Logger`, has a button, and crashes on `-crash`. Never act inside the user's own apps.
- Commit trailers: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` and `Claude-Session: https://claude.ai/code/session_01YLTf6Dyy2KwfG4zieP2irb`.

## Review Focus

1. A follow command whose app is closed or crashes in the window mid-follow (user taps Stop or the app dies): the command ends with the right result line and exit code, never hangs. → Task 5 test `Follow_ends_when_the_app_quits` + manual check.
2. Text an agent types containing quotes, `$`, backslashes, newlines, or non-ASCII (é, emoji): printable ASCII typed exactly, newline = Return, anything else exit 2 naming the character. → Task 8 test `Text_outside_printable_ascii_is_refused`.
3. Tap positions outside the screenshot (negative, beyond width/height) or a screenshot from another orientation than now: refused with exit 2, not clamped silently onto the wrong spot. → Task 8 tests `Positions_outside_the_screenshot_are_refused`, `A_changed_orientation_asks_for_a_new_screenshot`.
4. `--env` values with `=`, spaces, quotes and `--arg` values with spaces or a leading `-`: reach the app intact (quoted once for the launcher). → Task 4 test `One_shot_values_are_quoted_once`.
5. `init` in a fresh clone that already has a README and a `.gitignore` with some of the same lines: kept, lines appended once, nothing overwritten. → Task 2 test `Gitignore_merge_appends_only_missing_lines`.

---

### Task 1: Request transport and parsing groundwork

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/AgentRequest.cs`
- Modify: `windows/IosDevSetup/Services/CommandChannel.cs`, `Services/CommandLine.cs`, `Services/CommandServer.cs`
- Test: `windows/IosDevSetup.Tests/AgentRequestTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record AgentRequest(string Command, string? Project, bool WslPaths, bool Wait, IReadOnlyList<string> Positional, IReadOnlyDictionary<string, IReadOnlyList<string>> Options)` with `string ToJson()` / `static AgentRequest? FromJson(string)`.
  - `public static (AgentRequest? Request, string? Error) AgentRequest.Parse(string command, IReadOnlyList<string> args)`: generic option parsing driven by `CommandSpec` (per command: allowed options, which take a value, which repeat, positional count min/max). Replaces `CommandChannel.ParseOptions` (keep `ParseOptions` as a thin wrapper for existing callers or remove with its tests moved).
  - `public sealed record CommandSpec(string Name, int MinPositional, int MaxPositional, IReadOnlyDictionary<string, OptionKind> Options, bool OneAtATime)`; `public enum OptionKind { Flag, Value, Repeated }`; `public static IReadOnlyDictionary<string, CommandSpec> CommandSpecs.All`.
  - `public static TimeSpan? Durations.Parse(string text)` (`30s`, `2m`, `1500ms`; null when invalid).
  - `CommandChannel.Commands` becomes `CommandSpecs.All.Keys` in declaration order.
  - Pipe: client sends `agent\t<json>`; `CommandServer` handles `agent` like `run` today (busy check only when `spec.OneAtATime`; `OpenFromCommandLineAsync` only for commands that build — `build run test ipa clean launch`), and calls `MainWindow.RunAgentCommandAsync(AgentRequest request, Action<string> report) : Task<int>` (returns the exit code). Existing commands keep their behaviour through it.
- Consumes: nothing new.

- [ ] **Step 1: Write failing tests** in `AgentRequestTests`:
  `Existing_commands_parse_as_before` (`build --project C:\src\MyApp --paths wsl --no-wait` → Project, WslPaths true, Wait false); `Repeated_options_keep_their_order` (`run --arg a --arg "b c"` → Options["--arg"] == ["a","b c"]); `A_value_option_without_value_is_an_error`; `Unknown_option_names_the_option`; `Positional_count_is_checked` (`tap 1` → error containing "tap"); `Json_round_trips`; `Durations_parse` (InlineData `30s`→30 s, `2m`→120 s, `1500ms`→1.5 s, `0s`→null, `5`→null, `-1s`→null).
- [ ] **Step 2: Run** `dotnet test windows/IosDevSetup.Tests --filter AgentRequestTests -nologo` — Expected: compile FAIL (types missing).
- [ ] **Step 3: Implement** the records, `CommandSpecs.All` with the six existing commands (no new ones yet), `Durations.Parse`; switch `CommandLine.Run` and `CommandServer` to `agent\t<json>` (keep accepting the old `run\t...` line so an older exe still drives a newer window); `MainWindow.RunAgentCommandAsync` dispatches the six existing commands to today's code and returns today's exit codes.
- [ ] **Step 4: Run** full suite `dotnet test windows/IosDevSetup.Tests -nologo` — Expected: PASS (CommandArgsTests, DocsTests unchanged).
- [ ] **Step 5: Manual check** with the side-by-side test copy (`IOSDEVSETUP_DATA`, `IOSDEVSETUP_NO_BRIDGE=1`): `build` on a sample project prints as before, exit 0; `Build` exits 2.
- [ ] **Step 6: Commit** `CLI: parse each command from a spec and send it as JSON`.

### Task 2: `new` and `init` (command line and window)

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/ProjectInit.cs`
- Modify: `Services/Parsing/AgentRequest.cs` (specs), `Services/Actions.cs` (`NewProjectAsync`, new `InitProjectAsync`), `Dialogs/NewProjectDialog.xaml(.cs)`, `MainWindow.xaml.cs` (dispatch, the not-a-project notice), `CommandChannel.Usage`, `docs/cli.md`, `docs/user-guide.md`
- Test: `windows/IosDevSetup.Tests/ProjectInitTests.cs`

**Interfaces:**
- Produces (pure, `ProjectInit`): `static string? NameError(string name)` (moves `Actions.IsValidProjectName` rule: letter first, letters/digits/`_`, ≤ 60); `static string? BundleIdError(string id)` (invalid → message; `com.example.*` → "Use your own bundle ID: com.example is taken by everyone"); `static string? NameFromFolder(string folderName)` (drop invalid characters, ensure letter first; null if nothing left); `static IReadOnlyList<string> BlockingEntries(IEnumerable<string> entryNames)` (names not in the fresh-clone allow-list `.git README* LICENSE* .gitignore .gitattributes .github .vscode docs`, case-insensitive, plus `Package.swift`/`xtool.yml` which always block); `static string MergeGitignore(string? existing, string template)` (appends missing lines, keeps existing text and line endings).
- `Actions.InitProjectAsync(string folder, string name, string bundleId, Action<string> log, string template, bool initGit, CancellationToken ct) : Task<bool>` — `xtool new` in a temp folder under the data folder, move entries into `folder` without overwriting (README kept; `.gitignore` merged), bundle ID written, tests template applied, `git init` only without `.git`.
- The dialog and both commands use `ProjectInit` for checks; `--bundle-id` required for the commands.

- [ ] **Step 1: Failing tests:** `Names_follow_xtool_rules` (InlineData ok/bad); `Bundle_id_com_example_is_refused`; `Name_from_folder_drops_invalid_characters` (`my-app 2` → `myapp2`, `2go` → `go` (leading non-letters dropped), `---` → null); `Fresh_clone_entries_dont_block` (`.git`, `README.md`, `LICENSE`, `docs`); `Other_entries_block` (`Sources`, `Package.swift`, `notes.txt`); `Gitignore_merge_appends_only_missing_lines` (existing `".build/\nnode_modules/\n"` + template → keeps both, `.build/` once, order: existing then missing template lines); `Gitignore_merge_with_no_file_is_the_template`.
- [ ] **Step 2: Run** `--filter ProjectInitTests` — Expected: FAIL (compile).
- [ ] **Step 3: Implement** `ProjectInit`; `CommandSpecs` gain `new` (1 positional; `--bundle-id` value required, `--in`, `--template` app|tests, `--git`) and `init` (0 positional; `--bundle-id` required, `--name`, `--template`, `--git`), both OneAtATime, neither opens a project first. Dispatch: refuse without environment ready (exit 5, reason from `Build.Blockers()`), then create, then open the project in the window; result line = project path (per `--paths`).
- [ ] **Step 4: Window:** New project dialog gets "In a new folder" / "In this folder" (init into the open folder); `OpenFromCommandLineAsync`/Open folder's "Not an xtool project" path offers **Make it an iOS project...** when `BlockingEntries` is empty.
- [ ] **Step 5: Docs:** help lines for `new`/`init`; cli.md rows (Commands table, options), user-guide (New project dialog, the notice). Run full suite — Expected: PASS.
- [ ] **Step 6: Manual check** in the test copy: `new Demo --bundle-id com.<placeholder>.demo --in <scratch>` creates and opens; `init` in an empty scratch git repo with a README works; `init` in a folder with `Sources/` exits 2 listing it. (Don't sign or install: `new` doesn't build.)
- [ ] **Step 7: Commit** `CLI and window: create a project (new) or make a folder one (init)`.

### Task 3: `screenshot`

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/ScreenGeometry.cs` (size + orientation part only here)
- Modify: specs, `MainWindow.xaml.cs` (dispatch), `Services/Actions.cs` (reuse `ScreenshotAsync`), new small `Services/ScreenshotMemory.cs` (last shot per device UDID: width, height, time), help, cli.md
- Test: `windows/IosDevSetup.Tests/ScreenGeometryTests.cs`

**Interfaces:**
- Produces: `static (int Width, int Height)? ScreenGeometry.PngSize(ReadOnlySpan<byte> header)` (IHDR; null if not a PNG); `static string ScreenGeometry.Orientation(int w, int h)` ("portrait" if h ≥ w else "landscape"); `static string ScreenGeometry.DefaultShotPath(string projectFolder, DateTime now)`; `ScreenshotMemory.Remember(string udid, int w, int h)`, `ScreenshotMemory.Last(string udid) : (int W, int H)?`.
- Dispatch: `screenshot [--out <file.png>]`; any time (not OneAtATime); project from `--project`/cwd if it's a project, else the window's open project, else `<data folder>\screenshots`; device not ready → exit 5 with the device message.

- [ ] **Step 1: Failing tests:** `Png_size_is_read_from_ihdr` (bytes of a 2×3 PNG built in the test); `Not_a_png_gives_null`; `Orientation_from_size` (2360×1640 landscape, 1640×2360 portrait); `Default_path_is_in_the_xtool_folder` (`C:\src\MyApp`, 2026-12-11 21:31:05 → `C:\src\MyApp\xtool\screenshots\20261211-213105.png`).
- [ ] **Step 2: Run** `--filter ScreenGeometryTests` — FAIL.
- [ ] **Step 3: Implement**; result line `Screenshot: <path> (2360 × 1640 px, landscape)` with path per `--paths`; remember size per device.
- [ ] **Step 4: Help + cli.md**; full suite PASS.
- [ ] **Step 5: Manual:** test copy `screenshot --project <sample>` prints the path; open the PNG: upright.
- [ ] **Step 6: Commit** `CLI: screenshot`.

### Task 4: One-shot launch options and `launch`

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/LaunchOptions.cs`
- Modify: `Services/Actions.cs` (`LaunchOptions(projectPath)` → uses the pure builder; `LaunchAppAsync` / `LaunchWithConsoleAsync` take an optional `string? optionsOverride`), `Services/BuildService.cs` (`RunAsync`, `OpenAppAsync` accept a one-shot override), specs, dispatch, help, cli.md
- Test: `windows/IosDevSetup.Tests/LaunchOptionsTests.cs`

**Interfaces:**
- Produces: `public sealed record OneShotLaunch(IReadOnlyList<string> Args, IReadOnlyList<string> Env, string? ManagedConfigXml)` with `bool IsEmpty`; `static string LaunchOptions.FromSaved(string environmentLines, string? managedArgument, string typedArguments)` (exactly today's string); `static string LaunchOptions.FromOneShot(OneShotLaunch launch)` (each `--env` value `Wsl.Quote`d after checking `KEY=…` with KEY `[A-Za-z_][A-Za-z0-9_]*`, managed via `ManagedConfig.Argument`, each `--arg` value `Wsl.Quote`d); `static string? LaunchOptions.EnvError(string value)`.
- `run` and `launch` specs: `--arg` Repeated, `--env` Repeated, `--managed-config` Value (path resolved against the project like `ManagedConfig.ResolvePath`, read now; errors exit 2 naming the problem). `--console`, `--for` and `--until` are added in Task 5.
- `launch` = `Build.OpenAppAsync` with the override; OneAtATime; needs the app installed (the launcher's message otherwise, exit 1).

- [ ] **Step 1: Failing tests:** `Saved_options_build_todays_string` (env lines with `#` comment skipped, managed arg, typed args → expected string, same as current `Actions.LaunchOptions` output for the same prefs); `One_shot_values_are_quoted_once` (`--arg "-demo mode"`, `--arg "it's"`, `--env "GREETING=a b=c"`, `--env 'Q="x"'` → each value single `Wsl.Quote`); `Env_without_equals_is_an_error`; `Env_key_must_be_an_identifier` (`1A=x`, `A B=x` errors); `Managed_config_from_xml` (dict plist → `-com.apple.configuration.managed '...'`).
- [ ] **Step 2: Run** `--filter LaunchOptionsTests` — FAIL.
- [ ] **Step 3: Implement**; one-shot non-empty ⇒ saved options ignored for that launch (both run and launch); the Output panel line `Launch options from the command line (saved Run options not used).`
- [ ] **Step 4: Help + cli.md**; full suite PASS.
- [ ] **Step 5: Manual:** test copy on a scratch sample app: `launch --env FOO=bar --arg -demo` and confirm via the console (Task 5 not yet) — use the window's Console with ConsoleOnRun in the test copy's own settings, or a sample app that prints `ProcessInfo.processInfo.arguments` to its log.
- [ ] **Step 6: Commit** `CLI: run and launch with one-shot arguments, environment and managed config`.

### Task 5: Console follow (`--console`, `--for`, `--until`)

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/FollowLimit.cs`
- Modify: `Controls/AppConsoleView.xaml.cs` (take-over, line/end events for a follower), `Services/BuildService.cs` (console launch for one run regardless of `ConsoleOnRun`), specs (`--console` Flag, `--for` Value, `--until` Value on run/launch), dispatch, help, cli.md
- Test: `windows/IosDevSetup.Tests/FollowLimitTests.cs`

**Interfaces:**
- Produces: `public sealed class FollowLimit(TimeSpan? forDuration, string? until, TimeSpan defaultFor)` with `TimeSpan Deadline`, `bool Matches(string line)` (ordinal contains), `static string Ended(FollowEnd end, TimeSpan elapsed, string? until)` → result text; `public enum FollowEnd { AppQuit, AppCrashed, SawText, TimeUp, Detached, TakenOver }`.
- `AppConsoleView`: `event Action<string>? Line`; `event Action<FollowEnd, string?>? Ended` (detail = crash summary); taking over raises `Ended(TakenOver)` for the previous follower and writes "Taken over by a command-line launch." in the tab.
- Exit codes: AppCrashed → 1; all others → 0. Busy clears at `@@pid` as today.

- [ ] **Step 1: Failing tests:** `Default_for_is_used_without_options` (60 s); `Until_matches_part_of_a_line`; `Ended_texts` (TimeUp → `Stopped following after 60 s. The app is still running.`; SawText → `Stopped following: saw "ready". The app is still running.`; Detached → `Detached in the window. The app is still running.`; TakenOver → `Taken over by a command-line launch.`); `Follow_ends_when_the_app_quits` (AppQuit → `App quit.`); `Durations_over_an_hour_are_refused` (`--for 2h` → parse error, cap 1 h).
- [ ] **Step 2: Run** `--filter FollowLimitTests` — FAIL.
- [ ] **Step 3: Implement**; the crash text reuses `ShowAppQuitAsync`'s crash summary (`App crashed: <exception> at <File.swift:line>`).
- [ ] **Step 4: Help + cli.md** (exit codes for follow); full suite PASS.
- [ ] **Step 5: Manual:** test copy + scratch app that prints a line per second: `launch --console --until "3"` ends on the 3rd line exit 0; `--for 5s`; Stop in the window → `App quit.`; Detach → Detached line.
- [ ] **Step 6: Commit** `CLI: follow the app's console until it quits, a text or a time`.

### Task 6: `log`

**Files:**
- Create: `windows/IosDevSetup/Services/DeviceLogStream.cs` (moved out of `DeviceLogView`), `Services/Parsing/LogFormat.cs`
- Modify: `Controls/DeviceLogView.xaml.cs` (uses the stream service), `MainWindow.xaml.cs` (command-line run/launch hold the stream), specs, dispatch, help, cli.md
- Test: `windows/IosDevSetup.Tests/LogFormatTests.cs`

**Interfaces:**
- Produces: `public sealed class DeviceLogStream` (singleton `Shared`): `IDisposable Hold(string? appName)`, `LogBuffer Buffer`, `bool Running`, `event Action<LogEntry>? Entry`; command building identical to today's `DeviceLogView.StartAsync`. `static string LogFormat.Line(LogEntry e)` → `HH:mm:ss.fff LEVEL Process[pid] Subsystem: message` (LEVEL: DEBUG INFO NOTICE ERROR FAULT; no subsystem → omit `Subsystem: ` part; continuation lines indented 4 spaces); `static LogFilter LogFormat.Filter(string? app, string level, string? grep, bool allProcesses)`.
- `log [--level …] [--all-processes] [--grep <text>] [--for] [--until]`: prints buffer entries matching, then follows if asked (or 10 s when it had to start the stream); result `<n> log lines.`; any time.

- [ ] **Step 1: Failing tests:** `Line_format` (an entry with pid, subsystem; one without subsystem); `Multi_line_messages_are_indented`; `Default_level_hides_debug`; `Grep_is_case_insensitive`; `App_filter_matches_extensions` (`MyApp`, `MyAppWidget`).
- [ ] **Step 2: Run** `--filter LogFormatTests` — FAIL.
- [ ] **Step 3: Implement** the move (DeviceLogView keeps its UI and holds the stream while started), command-line `run`/`launch` hold it with the product name until the next command-line launch; `log` dispatch.
- [ ] **Step 4: Help + cli.md**; full suite PASS.
- [ ] **Step 5: Manual:** test copy: `launch` then `log --for 5s` shows the app's lines; the Device log tab still works (Start, filters, Pause).
- [ ] **Step 6: Commit** `CLI: log prints and follows the app's device log`.

### Task 7: `crashes`

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/CrashFormat.cs`
- Modify: `Controls/CrashesView.xaml.cs` (expose pull + symbolicate for a non-UI caller, or move them to `Services/CrashService.cs`), specs, dispatch, help, cli.md
- Test: `windows/IosDevSetup.Tests/CrashFormatTests.cs`

**Interfaces:**
- Produces: `static IEnumerable<string> CrashFormat.Lines(CrashReport r, Func<string, string> mapPath)` → `<time> <process>: <exception> (<signal>) <reason>` then one `<path>:<line>:<col>: <symbol>` per symbolicated app frame of the crashed thread (or `<image> + <offset>` when not symbolicated). `crashes [--since <duration>] [--all-apps]`: default since = last command-line run/launch time, else 24 h; result `<n> crash reports.` exit 0 (also when 0).

- [ ] **Step 1: Failing tests** using an existing fixture from `CrashReportTests`: `Report_header_line`; `Symbolicated_frames_as_compiler_locations`; `Unsymbolicated_frames_show_image_and_offset`.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** **Step 4: Help + cli.md**; suite PASS.
- [ ] **Step 5: Manual:** test copy with a scratch app that crashes on a launch argument (`--arg -crash` → `fatalError`): `launch --arg -crash --console` ends `App crashed: ...`, exit 1; `crashes` prints the `fatalError` line.
- [ ] **Step 6: Commit** `CLI: crashes prints the app's crash reports with the crashing lines`.

### Task 8: Touch (`tap`, `swipe`, `type`, `press`) and the setting

**Files:**
- Modify: `Services/Parsing/ScreenGeometry.cs` (pixel → native), create `Services/Parsing/HidText.cs`, create `Services/ScreenInput.cs` (HTTP posts to the screen server), `Services/AppSettings.cs` (`AllowCliTouch` = true), `Pages/SettingsPage.xaml(.cs)`, specs, dispatch, help, cli.md, user-guide
- Test: `ScreenGeometryTests.cs`, `windows/IosDevSetup.Tests/HidTextTests.cs`

**Interfaces:**
- Produces: `static (int X, int Y) ScreenGeometry.ToNative(double fx, double fy, int rotation)` (same results as `screen-core.js` `toNative` for 0/90/180/270/-90); `static string? ScreenGeometry.PixelError(int x, int y, int w, int h)` ("outside the screenshot (2360 × 1640)"); `static IReadOnlyList<int[]>? HidText.Chords(string text, out string? error)` (each char → usages, Shift `0xE1` for capitals/shifted symbols, `\n` → Return `0x28`, `\t` → Tab `0x2B`); `static int[]? HidText.Named(string name)` (return 0x28, delete 0x2A, tab 0x2B, escape 0x29, up 0x52, down 0x51, left 0x50, right 0x4F); `ScreenInput`: `Task<int> TapAsync / SwipeAsync / TypeAsync / PressAsync(..., Action<string> report, CancellationToken)` holding `ScreenServer.Shared.Acquire()`, waiting Ready ≤ 30 s, reading `/codec` rotation, posting with Basic auth.
- Refusals: setting off → exit 5 "The command line may not touch the device (Settings > Run)."; no screenshot of this device yet, or the current upright size (from `/codec` + rotation) differs from the remembered screenshot's → exit 2 "Take a screenshot first: tap positions are its pixels." / "The screen turned since the last screenshot: take a new one."; below iOS 27 → exit 5.

- [ ] **Step 1: Failing tests:** `To_native_matches_the_page` (InlineData rows copied from `Js/screen-core.test.js` cases, plus `-90` ≡ `270`); `Positions_outside_the_screenshot_are_refused` (`-1,0`, `2360,10` for 2360×1640); `A_changed_orientation_asks_for_a_new_screenshot` (pure helper `ScreenGeometry.SameUpright((w,h),(pw,ph,rot))`); `Letters_digits_and_symbols_map_to_us_usages` (`a`→[0x04], `A`→[0xE1,0x04], `1`→[0x1E], `!`→[0xE1,0x1E], `@`→[0xE1,0x1F], space→[0x2C], `\n`→[0x28]); `Text_outside_printable_ascii_is_refused` (`é` → error naming `é`; emoji); `Named_keys`.
- [ ] **Step 2: Run** `--filter "ScreenGeometryTests|HidTextTests"` — FAIL.
- [ ] **Step 3: Implement**; swipe: `contact` points every 16 ms over `--ms` (default 300), then `release`; type: per chord post `/key {usages}`, wait 30 ms, post `/key {usages: []}`, wait 30 ms; press home/lock via `/button`.
- [ ] **Step 4: Settings toggle, help, cli.md, user-guide**; full suite PASS.
- [ ] **Step 5: Manual** (approved device test): test copy, home screen: `screenshot`, `swipe` down from the middle → Spotlight, `type notes`, `press home`; `tap` on a scratch app's button and confirm with `screenshot`. Never inside the user's own apps.
- [ ] **Step 6: Commit** `CLI: tap, swipe, type and press on the device screen`.

### Task 9: Agent docs pass

**Files:** `docs/cli.md`, `CommandChannel.Usage`, `docs/user-guide.md`, `README.md`, `windows/IosDevSetup.Tests/DocsTests.cs`

- [ ] **Step 1:** DocsTests: help limit 60 → 100 lines (`Help_fits_a_screen`); every `CommandSpecs.All` option appears in the help and in a cli.md options row (extend `Cli_doc_has_a_row_for_every_option` to per-command options).
- [ ] **Step 2:** cli.md: "An agent's loop" example (launch --console --for, screenshot, tap, log, crashes), the AGENTS.md block extended with the new commands and the one-at-a-time rule; README Features line for agents.
- [ ] **Step 3:** Full suite PASS; personal-data scan of the diff (device names, UDIDs, Apple ID, team ID, user paths).
- [ ] **Step 4: Commit** `Docs: the agent commands`.
