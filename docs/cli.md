# Command line

`iOSDevSetup.exe` builds, tests and runs the iOS app of a project from a terminal, a script or an
AI agent. The command runs in the iOS Dev Setup window (started if needed), exactly as its toolbar
would, and its output is printed in the terminal as it comes, with the result on the last line.
`iOSDevSetup.exe --help` prints the short version of this page.

Examples below come from real runs. Paths, names and the device are replaced by placeholders:
the project is `C:\src\MyApp`, the app `MyApp`.

## Calling it from each shell

The exe is a windowed program, not a console one. Whether its output and exit code reach you
depends on how the shell starts it:

| Shell | Call | Output and exit code |
|---|---|---|
| Git Bash (Claude Code's Bash tool) | `iOSDevSetup.exe build` | captured, as usual |
| PowerShell | `iOSDevSetup.exe build 2>&1 \| Out-String` | captured; `$LASTEXITCODE` is the exit code |
| PowerShell, not piped | `iOSDevSetup.exe build` or `$x = iOSDevSetup.exe build` | **lost**: returns at once, no output, no exit code, while the build goes on |
| cmd | `iOSDevSetup.exe build` | lost: use PowerShell or bash |
| WSL | `/mnt/c/<folder>/iOSDevSetup.exe build --paths wsl` | captured, paths as `/mnt/c/...` |
| VS Code task | the tasks iOS Dev Setup writes (Ctrl+Shift+B) | captured, errors in Problems |

The exe isn't on `PATH`: call it by its full path, or add its folder to `PATH`.

## Commands

The project is the current folder, or the one given with `--project`. It must hold `xtool.yml`
and `Package.swift`. Builds use the scheme chosen in the window's toolbar (Debug or Release).

| Command | What it does | Needs | Returns |
|---|---|---|---|
| `build` | Builds the app into the project's `xtool` folder | | when the build ends |
| `run` | Builds, installs and opens the app on the device (closing the old one first) | the device, an Apple ID | once the app is open |
| `test` | `swift test` in WSL for the package's test targets (XCTest and Swift Testing) | | when the tests end |
| `stop` | Stops what is running: a build, a run, tests. Never refused as busy | | at once |
| `ipa` | Builds and writes a signed `.ipa` to the project's `xtool` folder | an Apple ID | when it's written |
| `clean` | Deletes the project's `.build` and `xtool` folders, without asking | | when they're gone |

Only one command runs at a time, whether started here or in the window. Files open in the
window's Code view are saved before `build`, `run`, `test` and `ipa`.

`iOSDevSetup.exe <folder>` (a folder and no command) opens that project in the window and prints
nothing.

## Options

| Option | Meaning |
|---|---|
| `--project <folder>` | The project. Default: the current folder. A `/mnt/c/...` path is accepted. Quote a path with spaces. |
| `--paths wsl` | Print file paths as `/mnt/c/...`, for a tool running in WSL. Default: `--paths windows`. |
| `--no-wait` | Return once the command has started, with exit code 0. Only the first lines are printed. |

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
  (a pipe into `grep` would hide the exit code):
  `iOSDevSetup.exe build > build.log 2>&1; echo $?; grep -E ': (error|warning):' build.log; tail -1 build.log`
- `run` prints the device's name and its UDID (`Installing to device: <name> (udid: ...)`). Leave
  them out of anything you publish.

Known limits, in this version:

- With `--paths windows`, a path containing a space comes out half converted, like
  `C:\src\My Projects/MyApp/Sources/MyApp/ContentView.swift`. Windows accepts the mix of `\` and `/`.
- Characters outside ASCII are printed as `?` (Swift Testing's symbols, accented file names).
- Some result lines name places in the window ("Open the Issues panel"): the same information is
  in the lines above.

## Exit codes

| Code | Meaning | What to do |
|---|---|---|
| 0 | Succeeded | Go on. |
| 1 | Failed; the last line says why | Compile errors or failed tests: fix them, run again. `Not signed in` or `Device not ready`: ask the user (see below). |
| 2 | Not a project, or bad arguments | Check `--project` (a folder with `xtool.yml` and `Package.swift`) and the spelling of the command and options. |
| 3 | The window didn't start | Ask the user to look at iOS Dev Setup. |
| 4 | Busy with another command | Wait until it ends and run again, or run `stop` first. |
| 5 | Didn't run; the output says why | Usually a file open in the window that couldn't be saved: ask the user. |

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

## Examples

A build with an error, from Git Bash in the project folder:

```
$ iOSDevSetup.exe build
===== Build =====
> xtool dev build -c debug
Building for debugging...
[6 / 31]
...
C:\src\MyApp\Sources\MyApp\ContentView.swift:33:19: error: cannot convert value of type 'String' to specified type 'Int'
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
$ iOSDevSetup.exe build --project C:\src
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
/mnt/c/src/My App/Sources/MyApp/ContentView.swift:33:19: error: cannot convert value of type 'String' to specified type 'Int'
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

Exit codes: 0 ok, 1 failed (the last line says why), 2 not a project or bad arguments,
3 the app didn't start, 4 busy (wait, run again), 5 didn't run (the output says why).
Errors come as `path:line:col: error: message`. Run `iOSDevSetup.exe --help` for details.

Ask me instead of retrying when the output asks to sign in with an Apple ID, to connect,
unlock or trust the device, or to fix something in iOS Dev Setup's window.
```

## How it works

The exe sends the command to the window over a named pipe and prints what comes back: see
[Command line and single instance](how-it-works.md#command-line-and-single-instance).
