# How it works

## Overview

```
 Windows                                                  WSL (Ubuntu)
┌──────────────────────────────────────────┐            ┌──────────────────────────────────┐
│ iOSDevSetup.exe                          │  wsl.exe   │ usbmux-bridge.py (root)          │
│   UsbmuxBridge ◄────────── stdin/stdout ─┼────────────┼─► serves /var/run/usbmuxd        │
│        │                                 │            │        ▲                         │
│        ▼ TCP 127.0.0.1:27015             │            │        │ usbmux protocol         │
│ Apple Mobile Device Service              │            │ xtool, ideviceinfo, idevicepair, │
│        │ Apple USB driver                │            │ idevicesyslog...                 │
└────────┼─────────────────────────────────┘            └──────────────────────────────────┘
         ▼
   iPhone / iPad (USB)
```

- **Toolchain**: Swift 6.4 (via swiftly), xtool and libimobiledevice are installed in WSL by
  `Scripts/wsl-install.sh`. xtool extracts the iOS SDK from an Xcode `.xip`. The script installs
  set versions (xtool, pymobiledevice3, swiftly, Swift), the ones the app was tested with, since
  sign-in, Run and the device panel read these tools' output; xtool's AppImage and swiftly's
  archive are checked against their SHA-256 and refused otherwise, and swiftly checks the Swift
  toolchain's signature. Update installs that set; a new version of the app moves it on.
- **Device**: Windows keeps it. Apple Mobile Device Service (part of Apple Devices / iTunes) owns it
  and speaks the usbmux protocol on `127.0.0.1:27015`, the same protocol `usbmuxd` speaks on Linux.
- **Bridge**: WSL 2 in NAT mode can't reach Windows' `127.0.0.1`. Instead of a port proxy and a
  firewall rule (both need administrator rights), the app starts `usbmux-bridge.py` in WSL through
  `wsl.exe` and talks to it over the process's stdin/stdout.

## The bridge

`usbmux-bridge.py` (run as root) stops any local `usbmuxd`, listens on `/var/run/usbmuxd`
(mode 0666) and multiplexes every client connection onto its stdout. `UsbmuxBridge.cs` reads the
frames, opens one TCP connection to the service per client, and pipes data both ways.

Frames, in both directions: `kind` (1 byte) + `connection id` (4 bytes) + `payload length` (4 bytes),
big endian, then the payload.

| Kind | Direction | Meaning |
|---|---|---|
| `O` | WSL → Windows | A client connected; open a connection to the service. |
| `D` | both | Data for that connection. |
| `C` | both | The connection closed on the sender's side. |

The bridge exits when its stdin closes, so it lives exactly as long as the app. Its `wsl.exe` also
keeps the WSL VM running.

## Why not usbipd

[usbipd-win](https://github.com/dorssel/usbipd-win) can pass the device into WSL, where Linux's own
`usbmuxd` drives it. Building, signing and reading device info work, but the device's USB link stalls
as soon as an app install starts (`[Connecting] 83%`, then every new connection fails with
`Mux error (-8)` until the device is detached). This is a known issue
([xtool#19](https://github.com/xtool-org/xtool/issues/19),
[usbipd-win#959](https://github.com/dorssel/usbipd-win/issues/959)), and xtool's documentation
recommends relaying to Apple's Windows service instead. If a device is still attached to WSL, the
status bar offers to move it back.

## Opening the app

`xtool dev run` builds, signs and installs, but doesn't open the app. Since iOS 17, opening an app
from a computer needs two things xtool and libimobiledevice don't do:

- a **developer disk image** signed by Apple's signing server for this device (personalized),
  mounted once per device restart, which enables the developer services;
- a **tunnel** to those services (CoreDevice / RemoteXPC), which replaced the old lockdown services.

`Scripts/launch-app.sh` uses [pymobiledevice3](https://github.com/doronz88/pymobiledevice3),
installed in a venv at `/opt/pymobiledevice3`, for both. Its userspace tunnel goes through the
usbmux bridge like everything else (no root, no TUN device). `USBMUXD_SOCKET_ADDRESS` points it at
the bridge's socket: in WSL it would otherwise try Windows' `127.0.0.1:27015`, unreachable in NAT
mode.

- `launch-app.sh launch <bundle ID>`: finds the installed app (xtool installs it as
  `XTL-<id>.<bundle ID>` with a free Apple ID), mounts the disk image if needed, and starts it
  (`developer dvt launch`).
- `launch-app.sh stop <bundle ID>`: runs before each install and closes every process whose
  executable is inside the app's folder, extensions included. iOS doesn't replace an app that was
  opened through the developer services, nor one whose broadcast extension runs: the install waits
  forever (`Installing 86%` / `0%`). Xcode closes the app before installing too. Extensions have no
  bundle ID in the process list, hence matching on the path.

Opening takes about 4 seconds, plus about 6 seconds the first time after a device restart (mount).

- `launch-app.sh console <bundle ID> [--env K=V]... [args...]` (Settings > Run > Open the app with
  its console): starts the app with `developer dvt launch --stream`, which keeps the app's standard
  output and error coming back to the PC. The script prints `@@pid <n>` once the app runs, then its
  output; a watcher polls `processes ps` every 3 seconds and prints `@@exited <n>` when the process
  is gone. The Console panel shows the output; on exit the window pulls new crash reports for the
  app and says whether it crashed or closed.
- Launch arguments and environment variables from the project's Run options are passed to
  `dvt launch` in all three modes. `dvt launch` takes the bundle ID and the arguments as one string
  and splits it with Python's `shlex.split`, so the script quotes each argument with `shlex.quote`
  (bash's `printf %q` writes a line break as `$'\n'`, which `shlex` doesn't read).

### Managed app configuration

An MDM pushes an app's configuration into its `com.apple.configuration.managed` defaults key. iOS
also reads launch arguments of the form `-key value` into `UserDefaults` (the argument domain), and
parses a value that is a property list: an XML plist arrives with its types (numbers, true/false,
dates, data, arrays, dictionaries), as from an MDM; the old-style `{key = value;}` form would give
strings only. So when the Run options name a plist file, every launch from the app passes
`-com.apple.configuration.managed '<plist ...>'` before the user's own arguments (`Services/Actions.cs`).

`ManagedConfig.Compact` (`Services/Parsing`) writes the file on one line: comments and the layout
between elements dropped, text kept exactly, line breaks and tabs inside values as `&#10;` and
`&#9;`. It refuses what iOS wouldn't read as a plist dictionary (an unknown element such as `<foo>`
would make iOS pass the whole text as a string) and anything over 30,000 characters (a Windows command
line holds 32,767). Run reads the file before building and stops with the reason if it can't be passed.

The argument only exists for launches from the PC: opened from the home screen, the app has no
configuration, and a change while it runs isn't pushed (`UserDefaults.didChangeNotification`): Run again.

## Device tools

`Scripts/device-tools.sh` wraps more of pymobiledevice3 for the Device view, through the same
bridge: `apps` (the apps you installed, as `bundle ID<TAB>name<TAB>version` lines), `uninstall`,
`crashes` (copies crash reports into a Windows folder, optionally only those whose name matches
the project's process), `screenshot` (needs the developer disk image, like opening an app) and
`profiles` (installed provisioning profiles as `app ID<TAB>expiry` lines: the status bar counts
down to the expiry of the newest one for the project's app; a free Apple ID's last 7 days).

The Device log follows the app and its extensions with `pymobiledevice3 syslog live --regex`, keeping
lines whose process name starts with the product name (a broadcast extension runs as
`<Product>Broadcast`), or the whole device with `idevicesyslog`. iOS sends `os_log`, `Logger` and
`NSLog` messages there; an app's standard output (`print`) only reaches the PC through the console
mode above. `Services/Parsing/LogLineParser.cs` splits each line into time, process, image, level
and message; the panel keeps the last 50,000 entries in a ring buffer (`LogBuffer`) and filters
them (`LogFilter`) by level, text (`!text` hides) and image, per project.

### Crash reports

`.ips` files copied from the device are parsed by `Services/Parsing/CrashReportParser.cs` (a JSON
header line, then a JSON body with the exception, threads and loaded images). For the frames of
the crashed thread (or the exception backtrace) that fall in the app's own binary,
`CrashSymbolicator` builds one `lldb --batch` command against the last build
(`xtool/<App>.app/<App>`), with each address made relative to the image's load address, and reads
`file:line` back from `image lookup -a`. Release builds have no line info for lldb to find.

### Monitor

`developer dvt sysmon process monitor` (filtered on the app's process name, every second) gives
CPU, memory footprint, threads and disk I/O as JSON lines; the panel keeps two minutes.

## The IDE shell

Every command (Run, Build, Clean, Open folder, Show issues...) has an id in `MainWindow.xaml.cs` and
runs through one method, whether it comes from a menu, a toolbar button, a keyboard shortcut or
the command palette.

- `Services/BuildService.cs` runs one project command at a time (build, run, export, clean, open
  or close the app) in this order for Run: Apple ID check, `EnsureDeviceAsync`, `launch-app.sh
  stop`, `xtool dev run`, `launch-app.sh launch`, and one retry after signing in again if xtool
  says the session expired. Its output goes to the Build channel of the Output panel.
- `Services/Parsing/IssueParser.cs` reads that output line by line. Swift prints diagnostics as
  `/mnt/c/.../File.swift:6:9: error: message` (with a source excerpt below, which is skipped);
  xtool and the linker print `error: ...` without a location. Summaries of errors already listed
  (`... failed with a nonzero exit code`, `Build failed`) are left out, duplicates are dropped and
  `note:` lines are attached to the issue above. `Services/Parsing/PathMap.cs` turns `/mnt/c/...` into
  `C:\...` and other Linux paths into `\\wsl.localhost\<distro>\...`. The other way, `PathMap.ToLinux`
  gives `C:\x` as `/mnt/c/x` and the distro's own share (`\\wsl.localhost\<distro>\x` or `\\wsl$\...`)
  as `/x`; any other place (another distro, a network share) has no Linux path, so such a folder
  isn't opened as a project. `wsl.exe --cd` refuses share paths, so commands there get the Linux
  path. FileSystemWatcher gets no events on the share: for a project there, the explorer reads its
  tree again when the window is activated, like the Code view already checks its open files.
- `Services/EditorLauncher.cs` opens a file at a line: VS Code (`--goto file:line:col`), found in
  its usual install folders or through `code.cmd` on PATH, or the program chosen in Settings. It
  starts the program with an argument list, never through a shell; without an editor a file opens
  in Notepad, because the path comes from build output and could name a program.
- `Services/Workspace.cs` keeps the open project and the recent list (in `settings.json`).
- `Services/AppSettings.cs` keeps `settings.json`. A save writes the whole file next to the old one
  and swaps them, keeping the old one as `settings.json.bak`, so a crash or a full disk leaves a
  whole file. A file that can't be read is copied to `settings.json.bad`; the `.bak` copy is used
  if it can be, the defaults otherwise, and a notice says which at start-up.
- The explorer (`Controls/ProjectExplorer`) reads folders when they are expanded and follows the
  disk with a `FileSystemWatcher`, ignoring build output so a build doesn't refresh it
  (`Services/ExplorerFilter.cs`: `.build`, `.swiftpm`, `.git` anywhere; `xtool`, `Packages`,
  `DerivedData`, `.bsp` only in the project folder, since a source folder deeper down may have one
  of those names). With "Build when a Swift file is saved", a save starts a build after 700 ms.
  New file, new folder, rename and delete are `Services/FileOps.cs`: nothing is ever replaced (an
  existing name is refused; for a change of case, another item with exactly that name, as a folder
  inside Ubuntu can hold both), a change of case renames in place, and delete moves
  to the Recycle Bin with `SHFileOperation` (inside Ubuntu, where Windows has none, the dialog says
  it deletes for good). Tabs on the item are closed first and reopened at the new path after a
  rename (or after a delete that didn't happen); an item with unsaved changes in a tab is left alone.
- `Services/ProjectConfig.cs` reads and writes what the Project page edits: `xtool.yml`, the
  Info.plist and entitlements it names (`Parsing/Plist.cs` reads and writes XML plists, keeping
  keys it doesn't know), and `Package.swift` (only the `.iOS(...)` platform line is changed;
  packages are read from it and `Package.resolved`). Paths in `xtool.yml` that leave the project
  folder are refused. Saving compares each file it would write with the text it read: if one
  changed on disk since (in the Code view or another program), nothing is written and the page
  offers to reload.
- Capabilities (`Parsing/Capabilities.cs`) follow xtool's signing (XKit
  `DeveloperServicesCapability.swift` and `DeveloperServicesAddAppOperation.swift`): it registers
  the capabilities it knows on the App ID, removes the others from it, and with a free team signs
  only the free ones and at most one App Group. Whether a team is free is learned from the lifetime
  of its provisioning profiles on the device (7 days free, a year paid; `device-tools.sh profiles`
  prints it) and kept in `settings.json`. Before Run and Export .ipa, `BuildService` writes the
  problems as `App.entitlements:<line>:1: warning: ...` lines, so they land in Issues at their key.
- The status bar's branch is read from `.git/HEAD`, without running git: a repository's own config
  can make even `git status` run commands (`core.fsmonitor`, filter drivers, `include`), and the
  project is read as soon as it's opened, before you chose to build anything from it.

### Tests

`swift test` runs in WSL in the project folder (`COLUMNS=200`, `--filter` for "Run failed" or one
test). `Parsing/TestOutputParser.cs` reads both XCTest (`Test Case '-[Suite test]' passed`) and
Swift Testing (`✔ Test name() passed`, `✘ Test name() recorded an issue at File.swift:12:5`)
output. Linux has no UIKit or SwiftUI, so the new-project template puts the app's views in
`#if canImport(SwiftUI)` and the logic in a `<Name>Core` target with a `<Name>CoreTests` target.

### Command line and single instance

`Program.cs` replaces the generated entry point. With a command (`build`, `run`, `test`, `stop`,
`ipa`, `clean`) the exe attaches to the calling console and sends `run<TAB>command<TAB>folder` to
the window over a named pipe (`iOSDevSetup-<hash of the data folder>`, current user only); the
window runs it like the toolbar would and streams each output line back (`L<TAB>line`), then the
exit code (`E<TAB>code`: 0 succeeded, 1 failed, 2 project not opened, 4 busy, 5 didn't run).
A command that doesn't run (nothing to build yet, a file not saved) says why: the window's notice
is sent as an output line too. Nothing waits on a dialog: a command started with the app waits
for its first status check instead of refusing, `clean` doesn't ask, Run without a sign-in says
to sign in at the window, and a project with unsaved tabs isn't closed for another. With a folder
alone, a second start hands it to the running window (`open<TAB>folder`) and exits; any other first
argument that isn't a command prints the help with exit code 2. `--paths wsl`
prints `/mnt/c/...` paths for VS Code's problem matcher when VS Code runs in WSL.

The exe is a windowed (GUI subsystem) program, so cmd doesn't hand it its `>` or `|`, and
PowerShell doesn't wait for it unless its output is piped: unpiped, its output goes to the console
it attaches to. Programs that start it with pipes (PowerShell's `2>&1 | Out-String`, Git Bash, VS
Code's process tasks, WSL interop, a script's process API) get the output and the exit code. When the
client starts the window, it first makes its own input and output handles non-inheritable, so the
window doesn't hold the caller's pipe open: a caller reading to the end returns when the client
exits, not when the window closes.

`Services/VsCodeSetup.cs` writes `.vscode/tasks.json` (process tasks calling the exe, with a
problem matcher for `file:line:col: error|warning: message`), `extensions.json` (Swift, WSL) and
`settings.json` (build output excluded from search and the file watcher). Files without its
"Written by iOS Dev Setup" marker are left alone. The tasks name this PC's copy of the exe, so
`.vscode/tasks.json` is added to the project's `.gitignore` (new projects have it; an existing
`.gitignore` gets it when VS Code is set up), and when a project opens, a tasks file the app wrote
for a copy elsewhere (the exe moved, or the project came from another PC) is rewritten. When the WSL extension is installed, VS Code is
started with `--remote wsl+<distro>` so the Swift extension's language server runs with the Linux
toolchain.

### Built-in editor

The Code view (`Controls/EditorView`) is [Monaco](https://github.com/microsoft/monaco-editor) in a
WebView2, for quick fixes; VS Code stays the editor for real sessions.

- Assets: the build downloads `monaco-editor` 0.58.0 from npm once, checks it against the
  version's published sha512, and keeps only what the page loads (the AMD build without the
  TypeScript, CSS and HTML workers or the translations: about 2 MB in the exe). The zip, the page
  (`Editor/editor.html`, `.css`, `.js`) and Monaco's license and third-party notices are embedded
  in the exe and unpacked once to `<data folder>\editor\<stamp>\` (`Services/Editor/EditorAssets.cs`).
- The page is served from the virtual host `editor.iosdevsetup.local` with
  `SetVirtualHostNameToFolderMapping(..., Deny)`. Its Content-Security-Policy allows only that
  origin. Navigation to anything but `editor.html` is cancelled; frames, new windows, downloads and
  permission requests are refused; script dialogs, the context menu, autofill, zoom and browser
  shortcuts are off; DevTools only in Debug builds; links in code aren't clickable.
- WebView2 starts with two browser arguments (`Services/Editor/EditorHost.cs`).
  `--host-resolver-rules="MAP editor.iosdevsetup.local ~NOTFOUND"`: Chromium asks the system
  resolver for the virtual host even though WebView2 answers from the folder, and holds the page's
  files until the lookup ends, about 2 s for a `.local` name; failing the lookup at once brings
  the first open to about half a second. `--disable-gpu`: the GPU process alone is about 70 MB, and
  plain text draws fine in software; with it the open editor costs about 115 MB.
- File contents travel only as JSON messages (`PostWebMessageAsJson` both ways,
  `Services/Editor/EditorProtocol.cs`); the page never gets a path or file URL it could load.
  Messages are accepted only from the editor origin and parsed into fixed types: host to page
  `init`, `open`, `show`, `close`, `reload`, `saved`, `markers`, `theme`, `fontSize`, `compare`,
  `requestTexts`, `keys`, `focus`; page to host `ready`, `changed`, `save`, `texts`, `key`,
  `cursor`, `fontSizeChanged`, `compareClosed`. `changed` carries only whether the tab is dirty;
  the host asks for the text (`requestTexts`) when it saves.
- What opens where is decided by `EditorPolicy` and `TextFile`: text files in the project open
  editable; files outside it, under `.build` or `xtool`, or marked read-only on disk open
  read-only; files over 2 MB, binary files and text that isn't UTF-8 or UTF-16 go to the external
  editor.
- Saving (`TextFile.Save`) keeps the file's encoding, BOM and line endings, writes a temporary file
  next to it and swaps it in with `File.Replace`, so a crash never leaves half a file. Build, Run,
  Test and closing the project save or ask first.
- Changes on disk: a `FileSystemWatcher` on the project (`DiskWatcher`: after 300 ms of quiet, or
  a second after the first change while a build keeps writing), a check when the window gets focus,
  and one more right before each save compare each open file's time and size. A clean tab reloads; a
  tab with unsaved edits gets a bar with Reload, Keep mine and Compare (Monaco's diff editor); a
  deleted file stays open with its text until it is saved again or closed.
- Squiggles come from the same issues as the Issues panel and from failed tests, mapped to the
  open files (`EditorMarkers`); a new build replaces them.
- Shortcuts: the page receives the app's shortcut table (including `keybindings.json`) and stops
  those chords in the capture phase, posting them to the host, which runs the command; editing
  chords the app doesn't use stay Monaco's. Chords match the Windows virtual key (Chromium's
  `keyCode`), like the app's accelerators, so they work the same on every keyboard layout; AltGr,
  which types characters, is never taken as Ctrl+Alt. Ctrl+S saves; Ctrl+M toggles Monaco's "Tab moves
  focus" so keyboard users can leave the editor; F6 moves between the editor, the explorer and
  the panel; Ctrl+Tab and Ctrl+Shift+Tab go around the tabs.
- Ctrl+P (Go to file) opens the palette's box over the project's files only, listed by path before
  anything is typed; `Parsing/FileSearch.cs` ranks them by name like the palette, a camelCase hump
  counting as a word start (`cv` finds `ContentView.swift`), and by path when the query has a `/`.
  The page posts the cursor 150 ms after it settles; the status bar shows it as Ln and Col.
- Without the WebView2 runtime (or if it fails to start) a notice says so and files open in the
  external editor. Of WebView2's process failures, only the browser or the page's renderer ending
  closes the editor; WebView2 restarts its GPU and utility processes by itself, and tabs stay.

## Device screen

On iOS 27 or later the Code view has a **Device** pane (Ctrl+Shift+D, View > Device, or the toolbar
button) and the **Screen** page shows the live device screen, which you can touch and type into.
The Screen page's "Open in its own window" button moves the view to a window of its own. On older
systems, or when the PC can't decode HEVC in hardware, both say so instead of a picture.

How it works: `device-tools.sh screen` mounts the developer disk image (as for opening an app) and then
`exec`s pymobiledevice3's `developer core-device display serve-web` in WSL as root, bound to
`127.0.0.1` on a random port with a random password that is new for each run. The app's own page
(`Screen/screen.html` and its scripts, embedded in the exe) is served by WebView2 at the server's
origin, so it can call the server directly. It decodes the HEVC stream with WebCodecs (in hardware)
and sends touches, keys and button presses back over the same connection. The password reaches the
page only in a web message from the app, never in a URL or the Output channel.

One server is shared by every view (the pane and the window). It stops 15 s after the last view hides
it, restarts when the device changes, and stops when the app exits; cancelling the run ends
pymobiledevice3 because of the `exec`. `Services/Screen/ScreenServer.cs` waits for `GET /codec` to
answer before the page connects.

Requirements: iOS 27 or later, and a PC whose GPU decodes HEVC in hardware.

Keyboard: keys go by physical key, so the device's hardware keyboard layout must match the PC's (for
example AZERTY on both). Ctrl acts as Command and Alt as Option (AltGr as Option alone). The app's own
shortcuts (F5, Ctrl+B, ...) still run app commands instead of reaching the device.

## Terminals

The bottom panel has a **Terminal** tab (Ctrl+`, or the Terminal menu's *New PowerShell terminal* and
*New bash terminal*). Each terminal is a tab named "PowerShell 1", "bash 1" and so on, and starts in
the project folder (in your home folder when no project is open). A shell that ends normally closes
its tab; one that fails keeps it with its exit code. bash runs as the distro's default user, as a
login shell, and sees the iPad through `USBMUXD_SOCKET_ADDRESS`, so `xtool` and the `idevice*` tools
work in it without extra setup.

Keys go to the shell, except the app's own: F-keys, every Ctrl+Shift and Alt+Shift chord, Ctrl+Tab,
Ctrl+J, Ctrl+`, Ctrl+digit, Ctrl+, and Ctrl+. still run app commands. Ctrl+C copies when text is
selected and otherwise interrupts the shell; Ctrl+V (and right-click) pastes. Every terminal ends
with the app.

The Terminal menu also has **Open PowerShell window here** and **Open bash window here**. Each opens
Windows Terminal (or a console window when it isn't installed) in the project folder. Executables
are started only from their fixed system locations, never from the project folder.

## Status checks

Every 20 seconds the app collects, in parallel:

- `Scripts/wsl-status.sh` in WSL: Swift, xtool, SDK and sign-in status, and the device through the
  bridge (`idevice_id`, `ideviceinfo`, Developer Mode from the `com.apple.security.mac.amfi` domain);
- Windows: whether Apple Mobile Device Service is installed and listening, the device's driver
  (a generic WinUSB driver hides it from the service), and usbipd state.

## Apple ID sign-in

The sign-in dialog runs `xtool auth login --mode password` and answers its prompts (`Apple ID:`,
`Password:`, `Code:`, team `Choice`) over stdin, so no terminal is needed. The password never
appears on a command line or in logs. Errors are reduced to a readable message (for example HTTP
503 pages from Apple's sign-in server).
