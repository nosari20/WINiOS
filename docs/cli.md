# Command line

`iOSDevSetup.exe` builds, tests and runs the iOS app of a project from a terminal, a script or an
AI agent. The command runs in the iOS Dev Setup window (started if needed), exactly as its toolbar
would, and its output is printed in the terminal as it comes, with the result on the last line.
`iOSDevSetup.exe --help` prints the short version of this page.

The command comes first, in lower case (`build`, not `Build`); anything else prints the help and
exits with code 2, so a typo never passes for success.

Examples below come from real runs. Paths, names and the device are replaced by placeholders:
the project is `C:\src\MyApp`, the app `MyApp`.

## Calling it from each shell

The exe is a windowed program, not a console one. Whether its output and exit code reach you
depends on how the shell starts it:

- **Git Bash** (Claude Code's Bash tool): `iOSDevSetup.exe build`. Output and `$?` as usual.
- **PowerShell**: always pipe it, then read `$LASTEXITCODE`:

  ```powershell
  iOSDevSetup.exe build 2>&1 | Out-String
  ```

  Not piped (`iOSDevSetup.exe build`, or `$x = iOSDevSetup.exe build`), the call returns at once
  with no output and no exit code, while the build goes on in the window.
- **WSL**: `/mnt/c/<folder>/iOSDevSetup.exe build --paths wsl` from the project folder. Output
  and `$?` as usual, paths as `/mnt/c/...`. For `--project`, see [Options](#options).
- **cmd**: output lost: use PowerShell or bash.
- **VS Code**: the tasks iOS Dev Setup writes (Ctrl+Shift+B) capture it, errors in Problems.

The exe isn't on `PATH`: call it by its full path, or add its folder to `PATH`.

## Commands

The project is the current folder, or the one given with `--project`. It must hold `xtool.yml`
and `Package.swift` (except for `new` and `init`, which make one). Builds use the scheme chosen in
the window's toolbar (Debug or Release).

| Command | What it does | Needs | Returns |
|---|---|---|---|
| `build` | Builds the app into the project's `xtool` folder | | when the build ends |
| `run` | Builds, installs and opens the app on the device (closing the old one first) | the device, an Apple ID | once the app is open, or installed but not opened (see below) |
| `launch` | Opens the app already installed on the device, without building (see [Launch options](#launch-options-run-and-launch)); the launcher's message and exit code 1 when it isn't installed | the device | once the app is open |
| `test` | `swift test` in WSL for the package's test targets (XCTest and Swift Testing) | | when the tests end |
| `stop` | Stops what is running: a build, a run, tests. Never refused as busy. With nothing running, closes the app `run` or `launch` opened, or the one the Console shows (a `--console` follow then ends `App quit.`); exit code 1 when closing it fails | | once stopped or closed |
| `ipa` | Builds and writes a signed `.ipa` to the project's `xtool` folder | an Apple ID | when it's written |
| `clean` | Deletes the project's `.build` and `xtool` folders, without asking | | when they're gone |
| `screenshot` | Saves the device's screen as a PNG and prints its path and pixel size; works while a build runs and never switches the window's project (see [Screenshot](#screenshot)) | the device | when it's saved |
| `tap` | `tap <x> <y>`: touches the screen at a pixel of the device's last `screenshot` (see [Touch](#touch-tap-swipe-type-press)) | the device, iOS 27 or later | when the finger is lifted |
| `swipe` | `swipe <x1> <y1> <x2> <y2> [--ms <n>]`: drags a finger in a straight line between two pixels of the last screenshot | the device, iOS 27 or later | when the finger is lifted |
| `type` | `type <text>`: types the text on the device's keyboard (US layout) | the device, iOS 27 or later | when it's typed |
| `press` | `press <key>`: presses `home`, `lock`, `return`, `delete`, `tab`, `escape`, `up`, `down`, `left` or `right` | the device, iOS 27 or later | when it's pressed |
| `log` | Prints the app's device log (`Logger`, `os_log`, `NSLog`) kept since `run` or `launch`, then follows new entries with `--for`/`--until`; works any time and never switches the window's project (see [Device log](#device-log)) | the device | when it's printed, or the follow ends |
| `crashes` | Copies the app's crash reports from the device and prints those since the last command-line `run` or `launch` (else the last 24 h), each with the crashing lines of the project's code; works any time and never switches the window's project (see [Crash reports](#crash-reports)) | the device | when they're printed |
| `new` | `new <Name> --bundle-id <id>`: makes a project in a new folder `<Name>`, then opens it in the window (see [Making a project](#making-a-project-new-and-init)) | xtool | when it's made |
| `init` | `init --bundle-id <id>`: makes the current folder (or `--project`), empty or a fresh clone, a project in place, then opens it | xtool | when it's made |

Two kinds of commands:

- `build`, `run`, `launch`, `test`, `ipa`, `clean`, `new` and `init` run **one at a time**, whether
  started here or in the window: while one runs, another is refused with exit code 4 (busy). They
  open their project in the window (the current folder's, or `--project`'s), switching from the one
  open there, as the person using it will see.
- `stop`, `screenshot`, `log`, `crashes`, `tap`, `swipe`, `type` and `press` work **any time**, even
  while a build runs, and never switch the window's project (`--project` only tells them which
  project's app or folder to use).

Files open in the window's Code view are saved before `build`, `run`, `test` and `ipa`.

A mistyped command, an option the command doesn't take (`Unknown option for <command>: <option>`)
or an option without its value (`<option> needs a value.`) prints that error, then the help, and
exits with code 2.

`Unknown request.` (exit code 2) for every command means the iOS Dev Setup window that is running is
older than this `iOSDevSetup.exe`; the next line says so. Ask the user to close it and start it
again.

Read the output as it comes. A caller that stops reading falls behind; about 100,000 lines behind,
the window closes the connection (`iOS Dev Setup closed the connection.`, exit code 1). A follow
(`--console`, `log`) then ends; any other command goes on in the window.

`run` can succeed (exit code 0) without opening the app: when Developer Mode is off (always so
on a device's first install), the last line is `Run succeeded: The app is installed. To open it,
turn on Developer Mode...`; when the device refuses to open it, `The app is installed, but it
couldn't be opened from here...`. Read the last line, and ask the user in both cases.

`stop` stops whatever runs, even a build the user started in the window: stop only what you
started.

`iOSDevSetup.exe <folder>` (a folder and no command) opens that project in the window and prints
nothing.

### Launch options (run and launch)

```
iOSDevSetup.exe run|launch [--arg <value>]... [--env KEY=VALUE]... [--managed-config <file.plist>]
```

For one launch, without touching the user's Run options (Project settings > Run):

- `--arg <value>`: one launch argument, passed as it is (spaces and quotes included). Repeat it for
  more; they keep their order.
- `--env KEY=VALUE`: an environment variable. `KEY` is a letter or `_`, then letters, digits or `_`;
  anything else is refused (exit code 2) before the window starts.
- `--managed-config <file.plist>`: a managed app configuration, read now and checked like the saved
  one (a property list whose top level is a dictionary, at most 30,000 characters on one line). A
  relative path is from the current folder. A missing or bad file: exit code 2 naming the file and
  the problem.

When any of the three is given, **none** of the saved Run options (arguments, environment,
managed configuration) is used for that launch, so the app gets exactly what the command line
says; the Output shows `Launch options from the command line (saved Run options not used).`
Nothing is saved: the next Run from the window uses the saved options again. Without them, the
saved options apply, as today. Build scripts (Project settings) are unchanged.

```
$ iOSDevSetup.exe launch --arg "-demo mode" --arg "it's" --env "PROBE=a b=c"
```

The app then gets the arguments `-demo mode` and `it's`, and `PROBE` set to `a b=c` (see the
`--console` example below, where the app prints them). `launch` ends with `Open app: done: The app is open on the device.` (exit code 0), or `Open app
failed: ...` after the launcher's reason (exit code 1), for example when the app isn't installed:
`run` installs it.

### Reading the app's output (--console)

```
iOSDevSetup.exe run|launch --console [--for <duration>] [--until <text>]
```

`--console` opens the app with its console for this launch, whatever the window's "Open the app
with its console on Run" setting says. The command prints what the app prints (`print()`, stdout
and stderr), one line each as it is, from the app's start: its first lines can come **before** the
run's result line (`Run succeeded: ...` or `Open app: done: ...`), since the app runs while the
launch is still reporting. After the result line it keeps printing until the first of:

| End | Last line | Exit code |
|---|---|---|
| The app quits (closed on the device, `stop`, Stop in the window) | `App quit.` | 0 |
| The app crashes (iOS wrote a crash report; it takes a few seconds), even while a `build` runs | `App crashed: <exception> at <File.swift:line>`, or `in <symbol>` when the report has no source line | 1 |
| A line holds the `--until` text (case-sensitive) | `Stopped following: saw "<text>". The app is still running.` | 0 |
| `--for` passes (default 60 s when neither `--for` nor `--until` is given; with `--until` alone, at most 60 minutes) | `Stopped following after 60 s. The app is still running.` | 0 |
| Detach in the window's Console tab | `Detached in the window. The app is still running.` | 0 |
| Another command-line `--console` launch takes the console | `Taken over by a command-line launch.` | 0 |

Ending the follow never stops the app: `stop` does. Busy ends once the app is open, as without
`--console`: while it follows, other commands (`screenshot`, `stop`, even another `run`) work from
another shell. If the command is killed, the follow ends quietly and the app keeps running.
An app that crashes in its first instant may show none of its printed lines (the device sometimes
doesn't deliver them); the crash is still reported, and `crashes` gives the line.
iOS keeps only about 25 crash reports per app per day: past that, a crash reads as "App quit."
and `crashes` finds nothing new until the next day.
Durations are `1500ms`, `30s` or `2m`, at most `60m`. For `run` and `launch`, `--for` and `--until` need `--console`;
`--console` doesn't go with `--no-wait`; an empty `--until` is refused (exit code 2 for each).
When the run fails or only installs the app, nothing is followed: its result line is the last.

An app that prints its arguments, its `PROBE` variable, then `tick 1`, `tick 2`... every second:

```
$ iOSDevSetup.exe run --console --until "tick 3" --arg "-demo mode" --arg "it's" --env "PROBE=a b=c"
...
args: ["-demo mode", "it\'s"]
env PROBE: a b=c
Run succeeded: The app is open on the device. Done in 14 s.
tick 1
tick 2
tick 3
Stopped following: saw "tick 3". The app is still running.
```

(`it\'s` is how Swift prints that string in an array.) With `--for 3s` instead, the last line is
`Stopped following after 3 s. The app is still running.`; with `iOSDevSetup.exe stop` from another
shell, `App quit.` (exit code 0). An app that crashes at start (exit code 1):

```
$ iOSDevSetup.exe launch --console --arg -crash
===== Open app =====
Launch options from the command line (saved Run options not used).
MyApp/MyAppApp.swift:20: Fatal error: crash requested by -crash
Open app: done: The app is open on the device.
App crashed: EXC_BREAKPOINT in MyAppApp.init()
```

The older follower, when a newer `--console` launch takes over, ends with `Taken over by a
command-line launch.` (exit code 0). Refused calls (exit code 2): `--for needs --console.`,
`--console needs to wait: leave out --no-wait.`

### Making a project (new and init)

```
iOSDevSetup.exe new <Name> --bundle-id <id> [--in <parent folder>] [--template app|tests] [--git]
iOSDevSetup.exe init --bundle-id <id> [--name <Name>] [--template app|tests] [--git]
```

They do what the window's File > New project does: `xtool new` (a SwiftUI app: `Package.swift`,
`xtool.yml`, `Sources`), the bundle ID written to `xtool.yml`, the template, and git if asked. The
last line is the project's folder (as `/mnt/c/...` with `--paths wsl`), and the window opens it.
They don't build: run `build` or `run` next.

- `--bundle-id` is required. Use the user's own prefix (`com.<you>.<name>`): ask them for it.
  `com.example.*` is refused (exit code 2): every xtool project starts with it.
- `new` makes `<Name>` in `--in`, or in the current folder. The name starts with a letter and has
  only letters, digits and `_` (60 at most): it becomes the Swift module. A folder of that name
  already there is exit code 2.
- `init` works on the current folder (or `--project`) when it is empty or a fresh clone: it may
  hold only `.git`, `README*`, `LICENSE*`, `.gitignore`, `.gitattributes`, `.github`, `.vscode`
  and `docs`. Anything else (an existing Swift package included) is exit code 2, naming the first
  few. The name defaults to the folder's name without the characters Swift refuses. The files
  there stay: README and LICENSE as they are, `.gitignore` with the build folders' lines added.
  When copying the project in fails half-way (exit code 1), what `init` copied is removed again
  and `.gitignore` put back as it was, so `init` can run on the folder again. `init` works only on
  a folder on this computer, and a `.gitignore` that is a link (symbolic link or junction) is exit
  code 2: `init` never reads or writes through a link (one already there under another name is kept).
- Exit code 5 when WSL or xtool isn't installed (the Environment checklist), 4 while another
  command runs, 1 when `xtool new` fails.

```
$ iOSDevSetup.exe new Demo --in 'C:\src'
Give --bundle-id com.<you>.<name>: ask the user for their own prefix (com.<you>).
$ iOSDevSetup.exe new Demo --in 'C:\src' --bundle-id com.example.demo
Use your own bundle ID: com.example is taken by everyone.
$ iOSDevSetup.exe new Demo --in 'C:\src' --bundle-id com.acme.demo --template tests
...
Bundle ID set to com.acme.demo.
Added DemoCore (logic to test) and DemoCoreTests; Product > Test runs them.
C:\src\Demo
$ iOSDevSetup.exe new Demo --in 'C:\src' --bundle-id com.acme.demo
C:\src\Demo already exists.
```

The first, second and last are exit code 2, the third 0. `init`, in a fresh clone (exit code 0),
then in a folder that already has `Sources` (exit code 2):

```
$ cd /c/src/clone && iOSDevSetup.exe init --bundle-id com.acme.clone --git
...
Added xtool's missing lines to your .gitignore.
Already a git repository: git init skipped.
C:\src\clone
$ iOSDevSetup.exe init --bundle-id com.acme.other
init works on an empty folder or a fresh clone; this one also has Sources.
```

### Screenshot

```
iOSDevSetup.exe screenshot [--out <file.png>]
```

Saves a PNG of the device screen, upright, in its current orientation. Without `--out` the file is
`<project>\xtool\screenshots\<yyyyMMdd-HHmmss>.png`, where the project is `--project` (or the current
folder) when that is an xtool project, else the project open in the window, else the data
folder's `screenshots` folder. It only reads the project: the window keeps its own. `--out` is a
path to a `.png` file in an existing folder (a relative one counts from the current folder); anything
else is exit code 2. The last line is the result, the path per `--paths`:

```
$ iOSDevSetup.exe screenshot --project 'C:\src\MyApp'
> Screenshot
Screenshot: C:\src\MyApp\xtool\screenshots\20261211-220045.png (2360 × 1640 px, landscape)
$ iOSDevSetup.exe screenshot --paths wsl
> Screenshot
Screenshot: /mnt/c/src/MyApp/xtool/screenshots/20261211-220049.png (2360 × 1640 px, landscape)
$ iOSDevSetup.exe screenshot --out shot.txt
--out must name a .png file: C:\src\MyApp\shot.txt
```

The last one is exit code 2. A device held upright gives `portrait` and its width smaller than
its height.

Without a device that is ready (plugged in, trusted, tools installed) it prints why and returns 5;
when the tool fails, 1 with its text. The size is remembered per device, for the touch commands.

### Touch (tap, swipe, type, press)

```
iOSDevSetup.exe tap <x> <y>
iOSDevSetup.exe swipe <x1> <y1> <x2> <y2> [--ms <n>]
iOSDevSetup.exe type <text>
iOSDevSetup.exe press <key>
```

They act on the device's screen as a finger and a keyboard would, so an agent can try the app:
take a `screenshot`, look at it, then touch what it shows. They need iOS 27 or later (they go
through the screen server the window's Screen view uses), run any time, even during a build, and
never switch the window's project.

- **Positions** are pixels of this device's last `screenshot` since the window started, as it was
  taken: whole numbers, `0,0` at the top left, up to the picture's width and height minus one.
  Without a screenshot they return 2 (`Take a screenshot first: tap positions are its pixels.`);
  outside it, 2 as well (`2360,10 is outside the screenshot (2360 × 1640): positions are its pixels,
  from 0,0 at the top left.`). When the device has turned since (portrait to landscape), they return 2 (`The
  screen turned since the last screenshot: take a new one.`): take another.
- `tap` puts a finger down and lifts it. `swipe` puts it down at the first point, moves it every
  16 ms along a straight line for `--ms` milliseconds (50 to 5000; default 300), and lifts it at the
  second. A swipe down from the middle of the home screen opens search.
- `type` types printable ASCII as a US keyboard (Shift, pressed first, for capitals and
  symbols); a line break presses Return. Another character (`é`, an emoji) returns 2, naming it.
  To type text starting with `--`, put `--` before it: `type -- --verbose`.
- `press` presses `home` or `lock` (the buttons), or the keys `return`, `delete`, `tab`, `escape`,
  `up`, `down`, `left`, `right`. Another name returns 2, listing them.
- A finger or key put down is always lifted, even when the command fails or is interrupted.

```
$ iOSDevSetup.exe screenshot
> Screenshot
Screenshot: C:\src\MyApp\xtool\screenshots\20261211-220045.png (2360 × 1640 px, landscape)
$ iOSDevSetup.exe tap 1180 790
Tapped 1180,790.
$ iOSDevSetup.exe type 'Buy milk and bread'
Typed 18 characters.
$ iOSDevSetup.exe swipe 1180 500 1180 1100
Swiped 1180,500 to 1180,1100.
$ iOSDevSetup.exe press home
Pressed home.
$ iOSDevSetup.exe tap 2360 10
2360,10 is outside the screenshot (2360 × 1640): positions are its pixels, from 0,0 at the top left.
$ iOSDevSetup.exe press nope
press can't press nope: press home, lock, return, delete, tab, escape, up, down, left, right.
```

The last two are exit code 2.

They return 5, saying why, when the user has turned off **Let the command line touch the device**
(Settings > Run: `The command line may not touch the device (Settings > Run).`), on a device below
iOS 27 (`Touch needs iOS 27 or later; screenshot works on this device.`), without a device ready,
or when the screen server fails or isn't ready within 30 s (its message).

### Device log

```
iOSDevSetup.exe log [--level debug|info|notice|error|fault] [--all-processes] [--grep <text>] [--for <duration>] [--until <text>]
```

Prints what the app logged with `Logger`, `os_log` or `NSLog` (its `print()` output is the
console's: `--console`). The device keeps no history: the window keeps the entries in a buffer
while its log stream runs, and every command-line `run` and `launch` starts the stream for the
app before it launches, so its first lines are kept. The stream stays on after the launch, whether
it succeeded or not. A stream held only by a command-line launch stops at the next command-line
`run` or `launch` (which holds its own, for its app), when the user clicks Stop in the window's
Device log tab (it shows Stop and "for the command line" while a launch holds the stream), or when
the window closes; a following `log` keeps it until that `log` ends. `log` prints the entries of the buffer,
oldest first, one per line:

```
HH:mm:ss.fff LEVEL Process[pid] Subsystem: message
```

`LEVEL` is `DEBUG`, `INFO`, `NOTICE`, `ERROR` or `FAULT`; `Subsystem: ` is left out when the entry
has none (or it is the process itself). The lines of a multi-line message follow, indented by 4
spaces. The last line is the result, `<n> log lines.`, and the exit code is 0 (even for 0 lines).

- The app is the product of the project (`--project`, or the current folder, when it is an xtool
  project, else the project open in the window), with its extensions (`MyAppWidget` for `MyApp`).
  The window's project isn't switched. Without a project, `--all-processes` is needed (else exit
  code 2: `Run log in a project folder, give --project, or use --all-processes.`).
- `--level`: that level and the ones above it; default `info` (debug entries are hidden, as in the
  window). `--grep`: only entries whose message, process or subsystem holds the text, in any case.
- Without `--for` and `--until` it prints the buffer and ends. When no stream was running for
  this request (none, or one reading another app, or one app for `--all-processes`), it holds
  the stream for its own request and follows for 10 s. With `--for` or `--until` it
  then prints new entries as they come, until the time passes or a new entry holds the `--until`
  text (case-sensitive; at most 60 minutes with `--until` alone). Not with `--no-wait`.
- The window has one stream, for the Device log tab, a following `log` and the latest command-line
  launch: it reads all processes when any of them asks for that, else the app of the latest one,
  restarting when that changes (the buffer stays).
- Without a device that is ready, it prints why and returns 5.

```
$ iOSDevSetup.exe launch
...
$ iOSDevSetup.exe log --grep "started"
22:50:32.026 INFO MyApp[1620] started
1 log lines.
```

### Crash reports

```
iOSDevSetup.exe crashes [--since <duration>] [--all-apps]
```

Copies the new crash reports from the device, as the window's Crashes tab does, and prints those
written since the last command-line `run` or `launch` of this window session (else in the last 24
hours; `--since` looks back as far as it says: `30m`, `2h`, `7d`, at most `30d`), oldest first, so
the newest is last. Each report is a line with its time (the device's clock), process, exception,
signal and reason, then one line per frame of the app's own code where it crashed (where an
uncaught exception was thrown, when the report has that), looked up in the project's last build
(its `xtool` folder) like the tab's "Find lines":

```
<path>:<line>:<col>: <symbol>
```

The path is per `--paths`. A frame that can't be looked up (no build, a build other than the one
that crashed, another app's code) prints as `<image> + 0x<offset>`, with the report's symbol when
it has one, and one line says why before the result. The last line is the result,
`<n> crash reports.`, and the exit code is 0 (even for 0 reports).

- The app is the product of the project (`--project`, or the current folder, when it is an xtool
  project, else the project open in the window). The window's project isn't switched. Without a
  project, `--all-apps` is needed (else exit code 2:
  `Run crashes in a project folder, give --project, or use --all-apps.`).
- `--all-apps`: every app's reports (and the system's, such as out-of-memory events); only the
  project's app, when there is one, is looked up in the build.
- Without a device that is ready, it prints why and returns 5; when copying fails, 1 with the
  tool's last line.

```
$ iOSDevSetup.exe crashes
2026-12-11 22:58:25 MyApp: EXC_BREAKPOINT (SIGTRAP) Trace/BPT trap: 5
C:\src\MyApp\Sources\MyApp\MyAppApp.swift:20:13: MyAppApp.init()
MyApp + 0x55f4: protocol witness for App.init() in conformance MyAppApp
MyApp + 0x55c8: static MyAppApp.$main()
MyApp + 0x5608: main
1 crash reports.
$ iOSDevSetup.exe crashes --since 40d
--since 40d: write a duration such as 30m, 2h or 7d, at most 30d.
```

The first line of a report is the crash; the next ones its frames: the one with a path is the
project's line to open (`MyAppApp.swift`, line 20), the `MyApp + 0x...` ones are frames without a
line (here, Swift's generated code). The last call is exit code 2.

## Options

| Option | Meaning |
|---|---|
| `--project <folder>` | The project. Default: the current folder. Quote a path with spaces. |
| `--paths windows\|wsl` | `wsl` prints file paths as `/mnt/c/...`, for a tool running in WSL. Default: `windows`. Any other value is an error (exit code 2). |
| `--no-wait` | Return once the command has started: exit code 0 whatever its result (2 and 4 still apply). The first lines may be printed. |
| `--arg <value>` | `run`, `launch`: one launch argument for this launch; repeatable, in order. See [Launch options](#launch-options-run-and-launch). |
| `--env KEY=VALUE` | `run`, `launch`: an environment variable for this launch; repeatable. |
| `--managed-config <file.plist>` | `run`, `launch`: a managed app configuration (a dictionary plist) for this launch. Any of these three replaces all the saved Run options for that launch; nothing is saved. |
| `--console` | `run`, `launch`: then print the app's output until it quits, `--until`'s text or `--for`'s time; see [Reading the app's output](#reading-the-apps-output---console). |
| `--for <duration>` | `run`, `launch` with `--console`, and `log`: follow at most this long (`1500ms`, `30s`, `2m`; at most `60m`). Default: 60 s without `--until` (`log`: no follow, or 10 s when it starts the stream). |
| `--until <text>` | `run`, `launch` with `--console`, and `log`: stop following at the first new line holding this text (case-sensitive). |
| `--level <level>` | `log`: `debug`, `info`, `notice`, `error` or `fault`: that level and the ones above. Default: `info`. |
| `--all-processes` | `log`: every process's entries, not only the project's app and its extensions. Needed without a project. |
| `--grep <text>` | `log`: only entries whose message, process or subsystem holds this text (any case). |
| `--since <duration>` | `crashes`: how far back to look (`30m`, `2h`, `7d`; whole numbers with `ms`, `s`, `m`, `h` or `d`; at most `30d`). Default: since the last command-line `run` or `launch` in this window session, else 24 h. |
| `--all-apps` | `crashes`: every app's reports, not only the project's app. Needed without a project. |
| `--out <file.png>` | `screenshot`: where to save: a `.png` path in an existing folder. Default: the project's `xtool\screenshots` folder. |
| `--ms <n>` | `swipe`: how long the drag lasts, in whole milliseconds from 50 to 5000. Default: 300. |
| `--bundle-id <id>` | `new`, `init`: the app's bundle ID, `com.<you>.<name>`. Required; `com.example.*` is refused. |
| `--in <folder>` | `new`: the folder the project's folder is made in. Default: the current folder. |
| `--name <Name>` | `init`: the project's name. Default: the folder's name, made valid (letters, digits, `_`, starting with a letter). |
| `--template app\|tests` | `new`, `init`: `app`, xtool's SwiftUI app (default), or `tests`, the same plus a Core library and its tests that `test` runs in WSL. |
| `--git` | `new`, `init`: `git init` (skipped when `.git` is there) and a `.gitignore` for the build folders. |

The project's path, per shell:

- **PowerShell**: `--project "C:\src\My App"`.
- **Git Bash**: single quotes, `--project 'C:\src\My App'` (in double quotes, `\\` becomes `\`),
  or `--project "C:/src/My App"`.
- **WSL**: `--project "$(wslpath -w <dir>)"`, which works for `/mnt/c/...` folders and for a
  project inside WSL (it gives `\\wsl.localhost\<distro>\...`). A `/mnt/c/...` path is also
  accepted as it is; a Linux path like `/home/me/MyApp` is not.

## Output

- The first line names the command (`===== Build =====`), the second the program it runs
  (`> xtool dev build -c debug`). Then come the lines of xtool, the compiler or `swift test`.
- **Compile errors and warnings**: `<path>:<line>:<column>: error: <message>` (or `warning:`), the
  form editors and problem matchers read. The compiler repeats the line with a caret below it.
- **Failed tests**: XCTest writes `<path>:<line>: error: <test> : <message>`; Swift Testing writes
  `Test <name> recorded an issue at <File>.swift:<line>:<column>: <message>` (the file name only).
- **The last line is the result**: `Build succeeded: ...`, `Build failed: 1 error: ...`,
  `Tests passed: ...`, `Run succeeded: The app is open on the device. ...`.
- Output can be long: progress lines like `[12 / 97]`, and on a failed compile the compiler's
  whole command line. To save reading, keep it in a file and read the errors and the last line
  (a pipe into `grep` would hide the exit code). In bash (Git Bash, WSL):
  `iOSDevSetup.exe build > build.log 2>&1; echo $?; grep -E ': (error|warning):' build.log; tail -1 build.log`
- `run` prints the device's name and its UDID (`Installing to device: <name> (udid: ...)`). Leave
  them out of anything you publish.

Known limits, in this version:

- With `--paths windows`, a path containing a space comes out half converted, like
  `C:\src\My Projects/MyApp/Sources/MyApp/ContentView.swift`. Windows accepts the mix of `\` and `/`.
- Characters outside ASCII are printed as `?` (Swift Testing's symbols, accented file names).
- Some result lines name places in the window ("Open the Issues panel"): the same information is
  in the lines above.
- For a project inside WSL (`\\wsl.localhost\...`), file paths stay `/home/...` even with
  `--paths windows`.

## Exit codes

| Code | Meaning | What to do |
|---|---|---|
| 0 | Succeeded | Go on. After `run`, a last line `The app is installed...` means the app isn't open: ask the user. |
| 1 | Failed; the last line says why | Compile errors or failed tests: fix them, run again. After `--console`, `App crashed: ...`: fix the crash. Anything else (`Not signed in`, `Apple ID sign-in needed`, `Device not ready`, `Install failed`): ask the user. |
| 2 | Didn't start | Not a project (`--project` must hold `xtool.yml` and `Package.swift`), a folder WSL can't reach, a mistyped command or option; for `run` and `launch`, a bad `--env` or `--managed-config` file, `--for`/`--until` without `--console`, `--console` with `--no-wait`; for `log`, no project and no `--all-processes`, a bad `--level`, `--for`/`--until` with `--no-wait`; for `crashes`, no project and no `--all-apps`, a bad `--since`; for `tap` and `swipe`, a position that isn't a whole number or is outside the last screenshot, no screenshot yet, or a screen turned since (take a new one); for `type`, empty text or a character it can't type; for `press`, an unknown key; for `new` and `init`, no `--bundle-id` (ask the user), a bad name, a folder already there or not empty, for `init`, a folder not on this computer (a network drive or share) or a `.gitignore` that is a link: fix the call. `The Code view has unsaved changes...`: ask the user. |
| 3 | The window didn't start | Ask the user to look at iOS Dev Setup. |
| 4 | Busy with another command, maybe the user's | Wait (half a minute or so) and run again. Don't `stop` what you didn't start. |
| 5 | Didn't run; the output says why | Usually missing setup (`Can't build yet: Missing: the iOS SDK`), or no device ready for `screenshot`, `log`, `crashes` or the touch commands; touch also needs iOS 27 and the setting **Let the command line touch the device** on: ask the user. |

If the last line isn't about your code, ask the user rather than retrying.

## What only the user can do

These need a person at the PC or the device. When the output asks for one of them, stop and ask
the user rather than retrying:

- **Sign in with an Apple ID** (`run` and `ipa`). The output says: `Sign in with your Apple ID in
  iOS Dev Setup (the account menu at the top right), then run this again.`
- **Connect, unlock and trust the device** (`run`). The result is `Device not ready: No device found.
  Plug in the iPhone or iPad with a USB cable and unlock it.` or asks to pair and tap Trust.
- **Turn on Developer Mode** on the device, and **fix the Environment checklist** (WSL, xtool, the
  iOS SDK) in the window.

An Apple ID without a paid membership signs apps for 7 days; after that `run` installs again.

## An agent's loop

How an agent tries its change on the device, from the project folder in Git Bash. Each step reads
the last line (and the exit code) before the next.

1. Build, install and open the app, reading what it prints for a few seconds (or until a line you
   expect, with `--until`):

   ```
   $ iOSDevSetup.exe run --console --for 3s
   ...
   Run succeeded: The app is open on the device. Done in 14 s.
   tick 1
   tick 2
   Stopped following after 3 s. The app is still running.
   ```

   Exit code 1 with compile errors: fix them and run again. A last line `Run succeeded: The app is
   installed...` means it isn't open: ask the user.
2. Look at the screen: open the PNG (an agent that reads images can), and find what to touch, in
   the picture's pixels.

   ```
   $ iOSDevSetup.exe screenshot
   > Screenshot
   Screenshot: C:\src\MyApp\xtool\screenshots\20261211-220045.png (2360 × 1640 px, landscape)
   ```

3. Touch it and type, at the positions read in that screenshot, then take a new one to see the
   result:

   ```
   $ iOSDevSetup.exe tap 1180 790
   Tapped 1180,790.
   $ iOSDevSetup.exe type 'Buy milk and bread'
   Typed 18 characters.
   $ iOSDevSetup.exe press return
   Pressed return.
   $ iOSDevSetup.exe screenshot
   ...
   ```

4. Read what the app logged with `Logger` since the run, and whether it crashed:

   ```
   $ iOSDevSetup.exe log --grep "started"
   22:50:32.026 INFO MyApp[1620] started
   1 log lines.
   $ iOSDevSetup.exe crashes
   2026-12-11 22:58:25 MyApp: EXC_BREAKPOINT (SIGTRAP) Trace/BPT trap: 5
   C:\src\MyApp\Sources\MyApp\MyAppApp.swift:20:13: MyAppApp.init()
   ...
   1 crash reports.
   ```

   A crash names the project's file and line: fix it, then go back to 1. `0 crash reports.` means
   none since that run.

Steps 2 to 4 work while a build runs and never switch the window's project; `run` is refused
(exit code 4) while the user's own build or run goes on: wait and try again. When done, `stop`
closes the app you opened.

## Examples

A build with an error, from Git Bash in the project folder:

```
$ iOSDevSetup.exe build
===== Build =====
> xtool dev build -c debug
Building for debugging...
[6 / 31]
...
C:\src\MyApp\Sources\MyApp\ContentView.swift:33:18: error: cannot convert value of type 'String' to specified type 'Int'
31 | }
32 |
33 | let count: Int = "not a number"
   |                  `- error: cannot convert value of type 'String' to specified type 'Int'
...
error: Build failed
Build failed: 1 error: Open the Issues panel (F8 goes to the first). xtool exit code 1.
$ echo $?
1
```

The same build once fixed (exit code 0):

```
Build complete! (25.14 secs)
Planning...
Wrote to C:\src\MyApp\xtool\MyApp.app
Build succeeded: Built. The app is in the project's xtool folder. Done in 29 s.
```

A failing Swift Testing test (exit code 1):

```
? Test triples() recorded an issue at LogicTests.swift:9:5: Expectation failed: double(3) == 9
? double(3) == 9  false
?   double(3)  6
? Test triples() failed after 0.001 seconds with 1 issue.
Note: Some test targets reported failures:
  - LogicTests (Swift Testing)
Tests failed: See the Tests panel.
```

Run on the device (exit code 0 once the app is open):

```
$ iOSDevSetup.exe run --project "C:\src\MyApp"
===== Build and run =====
> Close com.example.myapp on the device
> xtool dev run -c debug --usb
...
Installing to device: <device name> (udid: <udid>)
[Installing] 100%
[Verifying] 100%
Run succeeded: The app is open on the device. Done in 47 s.
```

A second command while one runs (exit code 4), and a folder that isn't a project (exit code 2):

```
$ iOSDevSetup.exe test
iOS Dev Setup is busy (Build). Stop it there, or run test when it ends.
$ iOSDevSetup.exe build --project 'C:\src'
C:\src isn't an xtool project (no Package.swift and xtool.yml).
```

From PowerShell, with a path containing a space:

```powershell
$out = & "C:\Tools\iOSDevSetup.exe" build --project "C:\src\My App" 2>&1 | Out-String
$LASTEXITCODE   # 0, 1, ...
```

From WSL (exit code 1 here), paths as WSL sees them:

```
$ /mnt/c/Tools/iOSDevSetup.exe build --project "/mnt/c/src/My App" --paths wsl
...
/mnt/c/src/My App/Sources/MyApp/ContentView.swift:33:18: error: cannot convert value of type 'String' to specified type 'Int'
Build failed: 1 error: Open the Issues panel (F8 goes to the first). xtool exit code 1.
```

## For your project's AGENTS.md or CLAUDE.md

Paste this into the iOS project's instructions for agents, with the exe's path on your PC. If the
file is committed, keep the path out of it (say "iOSDevSetup.exe, on PATH" and add its folder to
`PATH`), since it names your PC's folders.

```markdown
## Building and running on the device

This project is built with iOS Dev Setup (xtool in WSL). Use its command line, from the project folder:

- Git Bash: `"C:/Tools/iOSDevSetup.exe" build` (also `test`, `run`, `stop`, `clean`, `ipa`)
- PowerShell: `& "C:\Tools\iOSDevSetup.exe" build 2>&1 | Out-String`, then read `$LASTEXITCODE`.
  Always pipe: without it the call returns at once with no output.
- WSL: `/mnt/c/Tools/iOSDevSetup.exe build --paths wsl`
- The command comes first, in lower case. Stop only what you started.
- `build`, `run`, `launch`, `test`, `ipa`, `clean`, `new`, `init` run one at a time (exit 4 while
  another runs, maybe mine: wait, run again). The others work any time.
- Try a change on the device: `run --console --for 10s` (or `--until "<text>"`) prints what the
  app prints; `screenshot` saves the screen as a PNG (path on the last line); `tap <x> <y>`,
  `swipe <x1> <y1> <x2> <y2>`, `type <text>` and `press home|return|...` act on it, at pixels of
  that screenshot (iOS 27 or later); `log --grep <text>` prints what the app logged; `crashes`
  prints its crashes since the run, with the file and line.
- New project: `new <Name> --bundle-id com.<prefix>.<name>`: ask me for the prefix.

Exit codes: 0 ok (after `run`, "The app is installed..." means it isn't open: ask me),
1 failed (the last line says why), 2 not a project or bad arguments, 3 the app didn't start,
4 busy (wait, run again), 5 didn't run (the output says why).
Errors come as `path:line:col: error: message`. Run `iOSDevSetup.exe --help` for details.

Ask me instead of retrying when the output asks to sign in with an Apple ID, to connect,
unlock or trust the device, or to fix something in iOS Dev Setup's window.
```

## How it works

The exe sends the command to the window over a named pipe and prints what comes back: see
[Command line and single instance](how-it-works.md#command-line-and-single-instance).
