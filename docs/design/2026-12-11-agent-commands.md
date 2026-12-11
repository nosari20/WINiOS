# Agent commands: create, see, touch, launch with options, read output

Date: 2026-12-11. Status: design, for approval.

## Intent

An AI agent working in an iOS project already builds, tests and runs it through `iOSDevSetup.exe`
(see `docs/cli.md`). It can't see what the app shows, use it, launch it with other settings, or
read what it printed, logged or why it crashed: all of that is only in the window. The user wants
an agent to develop by itself: change code, run, look, tap through, read the output, fix, repeat,
without a person at the window.

## Goals

1. **See**: `screenshot` saves a PNG of the device screen and prints its path and pixel size.
2. **Touch**: `tap`, `swipe`, `type`, `press` act on the device as a finger and a keyboard would,
   with positions in the pixels of the last `screenshot`.
3. **Launch with options, once**: `run` and a new `launch` (open the installed app without
   building) take `--arg`, `--env` and `--managed-config` for that launch only.
4. **Read the app's output**: `run --console` / `launch --console` print the app's `print()`
   output until it quits or a limit is reached; the last line says how it ended (quit, crashed with
   the crashing line, or still running).
5. **Read the log**: `log` prints the app's device log (os_log, Logger, NSLog).
6. **Read crashes**: `crashes` fetches the app's crash reports and prints, for each, the
   exception and the crashing lines of the project's code.
7. **Create a project** (added by the user: "project creation/init, CLI and GUI"): `new` makes a
   project like File > New project; `init` makes an existing, nearly empty folder (a fresh clone)
   a project in place, from the command line and from the window.

Every new command, like the existing ones, runs in the window (started if needed), prints as it
goes, ends with a result line, and returns an exit code from the same table (0 ok, 1 failed,
2 bad call, 3 window didn't start, 4 busy, 5 didn't run: the output says why).

## Non-goals

- A debugger (breakpoints, stepping): impossible here, Apple only starts `debugserver` for Xcode.
- Saving options: nothing a command does changes Project > Run options or any setting (decided by
  the user: one-shot options, "option 1").
- An MCP server. It could later wrap the same commands.
- Touch on devices below iOS 27 (the screen server needs iOS 27; see Constraints).
- Multi-touch, gestures beyond one finger, hardware buttons other than Home and Lock.

## Anti-goals (a failure even if it works)

- A command that can block an agent's shell forever. Everything that follows output ends by
  itself: on its own event (app quit), on `--until <text>`, or at `--for <duration>`, with a default
  limit when none is given.
- A command that changes what the user set up: saved Run options, the console and log settings,
  the open project's files.
- Paths, device names or UDIDs leaking anywhere new (files written stay in the project's ignored
  `xtool` folder; printed text is the same as the window's).

## Approaches considered

1. **Through the running window, like today's commands** (chosen). New commands travel over the
   existing named pipe (`CommandServer`); the window does the work with what it already owns: the
   USB bridge, the shared screen server (`ScreenServer.Shared`), the device log stream, the console
   launcher, the crash parser and symbolicator. The user sees in the window what the agent does.
2. A separate tool talking to the device directly from WSL: would compete with the window for the
   bridge and the screen server, and duplicate the window's logic.
3. An MCP server inside the app: agents would see native tools, but every agent already runs
   shell commands; MCP can wrap these commands later.

The user left the how to Claude; Claude chose 1.

## How each part works today (what the build reuses)

- **Screenshot**: `Actions.ScreenshotAsync(file)` → `device-tools.sh screenshot` →
  `pymobiledevice3 developer dvt screenshot --userspace` (mounts the developer disk image). Any iOS
  version with the disk image. No scaling or rotation is applied.
- **Screen server** (iOS 27+): `ScreenServer.Shared.Acquire()` holds it (starts on first hold, stops
  15 s after the last). Ready state gives `Port` and `Password`; requests use HTTP Basic
  (`ScreenSupport.AuthHeader`). Endpoints, all JSON POST, as `Screen/screen.js` uses them:
  `/touch {type: contact|release, x, y}` with x, y in 0..65535 of the native (portrait) panel, a
  move being another `contact`; `/key {usages: [...]}`, the full set of HID usages held (empty
  releases all; modifiers are usages); `/button {name: home|lock, state: press}`. Rotation (degrees
  turning native into upright) is only in `/stream.bin`'s CONFIG and ROTATION messages;
  `screen-core.js` `toNative(fx, fy, rotation)` maps upright fractions to native.
- **Launch options**: `Actions.LaunchOptions(projectPath)` builds one string for `launch-app.sh`
  from saved prefs: `--env 'K=V'`..., `ManagedConfig.Argument(xml)`
  (`-com.apple.configuration.managed '<plist>'`, at most 30,000 characters), then the typed
  arguments. Run uses it; so does Product > Open app (`Build.OpenAppAsync`, no console).
- **Console**: `AppConsole.LaunchAsync` → `Actions.LaunchWithConsoleAsync` → `launch-app.sh console`
  (dvt launch `--stream`, `@@pid`, `@@exited`); the window then reports quit or crash
  (`ShowAppQuitAsync`: waits 4 s, pulls crashes, names exception, signal, key frame).
- **Device log**: `DeviceLogView` runs `pymobiledevice3 syslog live` (or `idevicesyslog`) filtered to
  the app's processes; lines go through the pure `LogLineParser` → `LogBuffer` (50,000 entries) →
  `LogFilter`. The view owns the stream (one instance), started on Run when "Follow the device log"
  is on. It's live only: the device gives no history.
- **Crashes**: `Actions.PullCrashesAsync` → `crash pull` into the data folder's `crashes\<Product>`;
  `CrashReportParser` (pure) and `CrashSymbolicator` (pure command building and lldb output
  parsing, against the last build's binary in `xtool\<App>.app`).
- **Busy rule**: `CommandServer` refuses commands while `BuildService.IsRunning` (build, install,
  open). The log stream, console, screen server and Device page are outside it.

## Design

### Commands and options

```
screenshot [--out <file.png>]
tap <x> <y>
swipe <x1> <y1> <x2> <y2> [--ms <duration>]
type <text>
press <name>                      home, lock, return, delete, tab, escape, up, down, left, right
run    [--arg <value>]... [--env KEY=VALUE]... [--managed-config <file.plist>] [--console] [follow]
launch [same options as run]      open the installed app without building
log    [--level debug|info|notice|error|fault] [--all-processes] [--grep <text>] [follow]
crashes [--since <duration>] [--all-apps]
new <Name> --bundle-id <id> [--in <parent>] [--template app|tests] [--git]
init --bundle-id <id> [--name <Name>] [--template app|tests] [--git]
follow = [--for <duration>] [--until <text>]       durations: 30s, 2m, 1500ms
```

Existing options (`--project`, `--paths`, `--no-wait`) apply to every command. Commands come
first, in lower case (the rule `CommandArgs` already enforces). Unknown options or bad values exit
2 with the reason and the help.

### Screenshot

- Saves to `<project>\xtool\screenshots\<yyyyMMdd-HHmmss>.png` unless `--out` is given (the `xtool`
  folder is build output, ignored by the project's `.gitignore`; `clean` removes it).
- Prints `Screenshot: <path> (<width> × <height> px, <orientation>)` as its result line, the path
  per `--paths`.
- Remembers the size and orientation for the touch commands (in the window, per device).

### Touch (iOS 27 or later)

- Positions are pixels of the screenshot as it was taken, origin top left. The window converts
  them: pixels → upright fractions (by the last screenshot's size) → native panel 0..65535 using the
  current rotation from `GET /codec` (a C# port of `toNative`, tested against the same cases as
  `screen-core.test.js`).
- Without a screenshot of this device since the window started, positions are refused (exit 2:
  "Take a screenshot first: tap positions are its pixels").
- The command holds `ScreenServer.Shared` for its duration (the 15 s linger keeps it warm between
  quick successive commands), waits until Ready (up to a limit), reads the rotation from
  `GET /codec`, then posts.
- `tap`: contact then release at one point. `swipe`: contact at the start, moves every ~16 ms
  along a straight line over `--ms` (default 300 ms), release at the end.
- `type`: each character → HID usages (US layout, Shift for capitals and shifted symbols), pressed
  then released; characters outside printable ASCII exit 2 naming the first one. Line breaks press
  Return.
- `press`: `home` and `lock` use `/button`; the others are keyboard usages (pressed, released).
- Below iOS 27, no device, or the server failing: exit 5 with the reason (the server's message, or
  "Touch needs iOS 27 or later; screenshot works on this device").
- Result line: `Tapped 120,640.` / `Swiped ...` / `Typed 12 characters.` / `Pressed home.`

### One-shot launch options

- `--arg` (repeatable; each value is one argument, quoted for the launcher), `--env KEY=VALUE`
  (repeatable), `--managed-config <file.plist>` (read and checked like the saved one, with
  `ManagedConfig`; a bad file exits 2 naming the problem).
- When any of the three is given, **none** of the saved Run options (arguments, environment,
  managed config) is used for that launch: the agent knows exactly what the app received. Without
  them, the saved options apply, as today.
- The options-string building moves to a pure function in `Services/Parsing` taking (saved prefs
  values, one-shot values), so both the window and the command line use it and it is tested.
- `launch` = Product > Open app on the device (no build), with the same options, console and
  follow options as `run`. It needs the app installed.
- "Before building" / "After building" scripts are unchanged (they belong to building, not launch).

### Console

- `--console` launches with the console for this launch, whatever the "Open the app with its
  console on Run" setting says, and the command keeps printing the app's output lines.
- It ends when the app quits (result `App quit.` → exit 0, or `App crashed: <exception> at
  <File.swift:line>` → exit 1, using the window's existing quit/crash report), at `--until <text>`
  (a line containing the text; result `Stopped following: saw "<text>". The app is still running.`,
  exit 0), or at `--for` (default **60 s** when neither is given; result `Stopped following after
  60 s. The app is still running.`, exit 0).
- Ending the follow detaches; it never stops the app. `stop` closes the app, as today.
- The busy rule is unchanged: run is busy until the app is open; following output afterwards
  doesn't block other commands (so an agent can `tap` from another shell while a console follows).

### Log

- The device log stream is started by every command-line `run` and `launch` (as if "Follow the
  device log" were on), so what the app logged after launch is kept in the window's buffer.
- `log` prints the buffered entries of the app (default level info and above; `--level`,
  `--all-processes`, `--grep` filter), then, with `--for`/`--until`, keeps following new ones.
  Without follow options it returns after printing the buffer. If no stream is running, it starts
  one and follows for 10 s by default (there is no history to print).
- Line format, one entry per line: `HH:mm:ss.fff LEVEL Process[pid] Subsystem: message` (multi-line
  messages indented). Result line: `<n> log lines.`
- The log stream moves out of `DeviceLogView` into a service the view and the command both use
  (the stream, `LogLineParser`, `LogBuffer` stay as they are).

### Crashes

- Pulls the app's reports (or every app's with `--all-apps`) like the Crashes tab, keeps those newer
  than `--since` (default: since the last command-line `run`/`launch`, else 24 h), symbolicates each
  against the last build like "Find lines (lldb)", and prints per report: time, exception, signal,
  reason, then the crashed thread's frames in the project's code as `<path>:<line>:<col>: <symbol>`
  (paths per `--paths`). Result line: `<n> crash reports.` (0 is still exit 0).

### New project and init

Today the window has File > New project (`NewProjectDialog` → `Actions.NewProjectAsync`):
`xtool new <name> --skip-setup` in a parent folder, the bundle ID written to `xtool.yml`, an
optional "tests" template (`ProjectTemplates.AddTestedCore`: a Core library and its test target,
testable with `swift test` in WSL), optional `git init` with the project `.gitignore`. Names:
`Actions.IsValidProjectName` (a letter, then letters, digits, `_`; 60 at most). There is no way to
turn an existing folder into a project.

```
new <Name> --bundle-id <id> [--in <parent folder>] [--template app|tests] [--git]
init --bundle-id <id> [--name <Name>] [--template app|tests] [--git]
```

- `new`: same steps as the dialog, in `--in` (default: the current folder), into `<parent>\<Name>`.
  `--bundle-id` is required (Claude's call): the dialog refuses `com.example.*` ("taken by
  everyone") and borrows the open project's prefix, which a script can't see; without it, exit 2
  "Give --bundle-id com.<you>.<name>" so the agent asks the user. Defaults: template `app`, no git.
  The dialog's checks (name, bundle ID) and the commands' are the same pure functions. The result line is the project's
  path; the window opens it (as the dialog does). Exit 2 for a bad name, an existing folder, a bad
  bundle ID; 5 when the environment isn't ready (WSL, xtool); 1 when `xtool new` fails.
- `init`: the project is the current folder (or `--project`). It must not already hold
  `Package.swift` or `xtool.yml`, and may hold only files a fresh repository has: `.git`,
  `README*`, `LICENSE*`, `.gitignore`, `.gitattributes`, `.github`, `.vscode`, `docs`. The name
  defaults to the folder's name made valid (letters, digits, `_`, starting with a letter; refused
  with exit 2 if nothing valid is left). It runs `xtool new` in a temporary folder and moves the
  result in, without overwriting: an existing `README` or `.gitignore` is kept, and the project's
  `.gitignore` lines are appended to it when missing. `--git` runs `git init` only if there's no
  `.git` yet. Any other file present: exit 2 listing the first few ("init works on an empty folder or
  a fresh clone"). Turning an existing Swift package into a project is out of scope.
- **In the window**: File > New project gets a choice "In a new folder" (today) / "In this folder"
  (init), and opening a folder that isn't a project and qualifies for init shows a notice with a
  **Make it an iOS project...** button opening the same dialog in init mode.
- The steps (name rules, default bundle ID, which files allow init, merging `.gitignore`) are pure
  functions in `Services/Parsing`, tested; the dialog and the commands call them.
- `new` and `init` are refused while a build runs (busy, exit 4) and don't need a device.

### Help and docs

- `--help` gains these commands. Its limit moves from 60 to 100 lines (`DocsTests`); details stay in
  `docs/cli.md`, which gets a section per command, an "agent loop" example (run --console, screenshot,
  tap, log, crashes) and the AGENTS.md block extended.
- `DocsTests` keeps checking that the help and cli.md name every command and option.

### Settings

- A new setting, **Settings > Run > Let the command line touch the device** (on by default), lets
  the user turn off `tap`, `swipe`, `type` and `press` (they then exit 5 saying it's off). The other
  commands only read.

## Constraints

- Windows app, WinUI 3 / .NET 10; logic that can be pure goes in `Services/Parsing` with tests
  (CONTRIBUTING.md rules). Commands in WSL via `Wsl.RunAsync`, values quoted with `Wsl.Quote`.
- Touch needs the screen server: iOS 27+, the developer disk image, pymobiledevice3 installed.
- One device at a time (the app's limit).
- The help stays within 100 lines of 100 characters.
- No personal data in tests, docs, screenshots committed to the repo.

## Unknowns to settle first (a spike, before planning the touch part in detail)

1. The orientation and pixel size of `dvt screenshot` PNGs relative to the panel, upright or native,
   in portrait and landscape, so pixel → native is right.
2. Reading the rotation from `/stream.bin` without decoding video: message framing, how soon CONFIG
   arrives.
3. Typing through `/key`: whether press-then-release per character is reliable at speed, and whether
   a delay is needed.
4. Whether `dvt launch --stream` (console) and `syslog live` (log) can run together, and with the
   screen server, on one device.

## Spike results (2026-12-11, on an iPad in landscape, iOS 27)

1. `dvt screenshot` returns the screen **upright, in its current orientation**, at panel pixels
   (2360 × 1640 in landscape for a 1640 × 2360 panel). Tap pixels map to upright fractions directly.
2. Rotation needs no stream reading: `GET /codec` returns `{"display": {"width": 1640, "height":
   2360, "rotation": -90}}`. Normalise like `toNative` (`((r % 360) + 360) % 360`, so -90 is 270).
   The stream sent no CONFIG/ROTATION message while the orientation stayed the same. Each touch
   command reads `/codec` once, just before posting. The server was ready 2.5 s after start.
3. Typing through `/key`: press then release with **30 ms** after each request was reliable
   ("notes" typed into search); without pauses the characters were lost.
4. The console launch (`launch-app.sh console`), `syslog live` (all processes, ~2,500 lines/s) and
   the screen server ran together on one device without errors. The console-wins fallback isn't
   needed. The app's log lines carry its process name (the product name), not its display name.
5. A swipe as `contact` points every 16 ms then `release` opened Spotlight from the home screen.

## Shared resources and busy rules (Claude's calls, after the builder check)

- **Busy**: only commands that use `BuildService` (`build`, `run`, `test`, `ipa`, `clean`,
  `launch`, `new`, `init`) keep the one-at-a-time rule (exit 4). `screenshot`, `tap`, `swipe`,
  `type`, `press`, `log` and `crashes` run at any time, including during a build or another
  command's follow. The help's rule becomes: "build, run, test, ipa, clean, launch, new, init: one at
  a time, here or in the window; the others any time".
- **Project**: commands that don't build (`screenshot`, touch, `log`, `crashes`) never switch the
  window's open project. They use the project given (`--project` or the current folder, when it is
  a project) only for what belongs to it: where screenshots go, the app name for `log` and
  `crashes`, the build `crashes` symbolicates against. Without one, they use the window's open
  project; without that, `screenshot` saves to the data folder's `screenshots`, and `log`/`crashes`
  need `--all-processes`/`--all-apps`.
- **Console**: one at a time, as today. A command-line `--console` takes it over from whoever has it
  (the window or another shell); the window's Console tab and the previous follower each get a line
  "Taken over by a command-line launch." (the previous command ends with exit 0 and that line). If
  the user clicks Detach in the window, the following command ends: `Detached in the window. The
  app is still running.`, exit 0. Stop in the window closes the app: the command ends as "App quit"
  (exit 0).
- **Log stream**: the window's one stream becomes a shared service with holders (like the screen
  server): the Device log tab, a following `log` command, and each command-line launch hold it.
- **If the spike finds the console, the log stream and the screen server can't run together**
  on one device, the console wins (it is the launch), the log stream waits for the console to end,
  and `log` says so.
- **If the spike finds rotation can't be read without decoding video**, or screenshots aren't
  upright: touch ships for portrait only and refuses in landscape with exit 5, saying so.
- **Phases**: the plan does the spike first, then create (`new`, `init`), see (`screenshot`),
  launch options and `launch`, console, log, crashes, and touch last, each shippable alone.

## Left to the builder

- The pipe request format for commands with arguments (today a tab-separated line).
- Names of new classes and where the moved log stream lives.
- Exact wording of result lines beyond those given, within the CLI's style.
- Timeouts (waiting for the screen server, for `crash pull`) and the swipe step rate.
- How the window shows that a command-line touch happened (e.g. a line in Output).
