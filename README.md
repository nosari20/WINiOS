# iOS Dev Setup

Build iOS apps on Windows and run them on a real iPhone or iPad, without a Mac.

iOS Dev Setup is an IDE built around your editor: you write code in VS Code (or any editor), fix a
line in its built-in Code view, and it does the rest, like Xcode would. It is a single Windows app (one `.exe`, nothing to install) that
sets up and drives [xtool](https://github.com/xtool-org/xtool) in WSL: it installs the toolchain,
signs you in with your Apple ID, connects your device over USB, builds, signs and installs your app,
opens it, lists the compiler's errors, runs your tests, follows the device log and the app's output,
reads crash reports and shows the device screen.

![A sample project after a failed build: the explorer on the left, the project overview, and the Issues panel listing one error and one warning by file](docs/images/build-issues.png)

> Not affiliated with Apple. iPhone, iPad and Xcode are trademarks of Apple Inc.

> [!WARNING]
> **No App Store or TestFlight from Windows yet** (checked on 2026-12-11, xtool 1.24.0 and
> 2.0.0-beta.2). iOS Dev Setup builds and installs apps on your own devices. Publishing them still
> needs a Mac for the last step: see [Publishing on the App Store](#publishing-on-the-app-store).

## Features

The window is laid out like an IDE: a toolbar with Run, the scheme and the device; the project's
files on the left; the Project, Screen, Device, Environment, Code and Settings views in the middle;
and the Output, Issues, Tests, Device log, Console, Crashes and Monitor panels below.

- **Projects**: open a folder, reopen a recent one, or create a new SwiftUI app (`xtool new`) with
  your bundle ID, optionally with a tested core library, a git repository and VS Code set up. The
  explorer shows the project's files (without build output) and follows changes on disk;
  double-click opens a file in the Code view. Right-click (or the command palette) makes a new file
  or folder, renames (F2) and deletes (Del, to the Recycle Bin).
- **Project settings** without editing plists: bundle ID, display name, version, minimum iOS, icon,
  orientations, permission texts, URL schemes, entitlements, Swift packages (resolve and update),
  launch arguments, environment variables and pre/post-build scripts.
- **Managed app configuration without an MDM**: in Project settings > Run options, choose the plist you'd
  give your MDM. Each time the app is opened from here it gets it in
  `UserDefaults.standard.dictionary(forKey: "com.apple.configuration.managed")`, typed like an MDM's.
- **Run (F5), Build (Ctrl+B), Stop (Shift+F5)**, Debug or Release, export a signed `.ipa`, clean
  the build folder. Run builds, signs, installs and opens the app on the device, closing the old one
  first. Progress shows in the toolbar's activity area, like Xcode's.
- **Issues**: compiler errors and warnings are listed with file and line; double-click (or F8 for
  the next one) opens the file at that line in the Code view, with the error underlined.
- **Quick edit (Ctrl+5)**: the Code view is a small editor for fixing what a build or a test found
  without leaving the window: tabs, Swift highlighting, the build's errors and failed tests
  underlined at their line, find and replace, undo. Ctrl+S saves with the file's own encoding and
  line endings; Build, Run and Test save first, and nothing unsaved is lost on close (it asks).
  Changes made on disk by another program show up, and a conflict with unsaved edits offers
  Reload, Keep mine or Compare. Files outside the project and build output open read-only.
  **Open in VS Code** (Alt+Shift+O) continues in VS Code at the same line; Settings can send every
  file there instead, or to any other editor.
- **Tests (Ctrl+U)**: `swift test` in WSL for the package's test targets (XCTest and Swift
  Testing), results per test, failures open at their line; run the failed ones or one test again.
  Code that needs UIKit or SwiftUI can't run there (no simulator), so keep logic in its own target:
  the new-project template does.
- **Output** per channel and a **Device log** that follows your app and its extensions (os_log,
  Logger, NSLog), started automatically when Run opens it, with level chips, text and image
  filters, saved per project.
- **Console** (opt-in): Run opens the app attached to the panel, which then shows `print()` output,
  and tells a crash from a normal exit.
- **Crashes**: crash reports copied from the device, with the line of your code where it crashed
  (lldb on the last build); a crash right after Run is shown by itself.
- **Monitor**: CPU and memory of your app while it runs.
- **Command line and VS Code tasks**: `iOSDevSetup.exe build|run|test|stop` runs the command in the
  open window and prints its output. In cmd and PowerShell, `>` and `|` don't capture that output
  (Windows passes them to console programs only); VS Code's tasks and WSL do. Setting up VS Code
  writes a `tasks.json` (Ctrl+Shift+B builds, errors go to VS Code's Problems) and opens projects in
  WSL when the WSL extension is installed, so the Swift extension completes code with the Linux
  toolchain.
- **For AI agents**: the command line also lets an agent try its change on the device by itself:
  `run --console` prints what the app prints, `screenshot` saves the screen, `tap`, `swipe`, `type`
  and `press` drive it (iOS 27 or later; a setting turns them off), `log` and `crashes` print the
  app's log and crashes with their lines, and `new`/`init` make a project
  ([An agent's loop](docs/cli.md#an-agents-loop)).
- **Device**: the device menu in the toolbar shows its state and the one action that fixes it
  (Pair, Start service...). The Device view lists the apps you installed (open, close, uninstall),
  takes screenshots and copies crash reports.
- **Device screen** (iOS 27 or later): the Device pane (Ctrl+Shift+D) and the Screen page show the live
  device over the USB cable and send your mouse and keyboard to it. Nothing to install on the device.
- **Terminals**: a Terminal tab in the bottom panel (Ctrl+`) with PowerShell and bash (WSL) tabs that start in the project folder; the Terminal menu also opens them in their own window.
- **Apple ID sign-in** built in, including the two-factor code and team choice. A free Apple ID
  works; the status bar counts down the 7 days before the app needs a new Run.
- **Environment**: a checklist of the one-time prerequisites (WSL, Swift and xtool, Apple Mobile
  Device Support, the iOS SDK from an Xcode `.xip`) and first steps (Apple ID, device trust,
  Developer Mode, a first app), each with a button that fixes it. It opens by itself on first run.
- **Keyboard first**: menus with shortcuts, every command in a palette (Ctrl+Shift+P), go to a
  project file by name (Ctrl+P), Ctrl+Tab between open files, shortcuts editable in
  `keybindings.json`. Light, dark and compact themes; notifications when a long build
  ends in the background.

| | |
|---|---|
| ![The Tests panel: five passing tests and one failed expectation, with the values that made it fail and its file and line](docs/images/tests.png) | ![The command palette filtered by "dev", listing device commands with their shortcuts](docs/images/command-palette.png) |
| **Tests**: results per test, with the values behind a failed expectation | **Command palette** (Ctrl+Shift+P): every command, with its shortcut |
| ![The Environment checklist: WSL, build tools, Apple Mobile Device Support, the Xcode download, the iOS SDK and the Apple ID, each marked done](docs/images/environment.png) | ![The project's Info and permissions tab: orientation checkboxes for iPhone and iPad, permission texts and URL schemes](docs/images/project-settings.png) |
| **Environment**: the one-time setup as a checklist | **Project settings**: orientations, permissions, URL schemes, without plists |
| ![The Screen page: the live iPad screen showing an app's welcome sheet, with Home, Lock, screenshot and pop-out buttons above it](docs/images/device-screen.png) | ![The Code view with a source file open and the Terminal tab below: a PowerShell tab and a bash tab, the bash one showing the Swift and xtool versions and the project's xtool.yml](docs/images/terminal.png) |
| **Device screen**: the live device, driven with your mouse and keyboard | **Terminal** (Ctrl+`): PowerShell and bash (WSL) tabs in the project folder |

![The Code view after a failed build: two tabs, one with unsaved changes, the line with the error underlined in red, the cursor's line and column in the status bar, and the Issues panel below with the same error](docs/images/quick-edit.png)

## Requirements

- Windows 10 (2004 or later) or Windows 11, x64.
- WSL 2. The app installs Ubuntu for you if needed.
- [Apple Devices](https://apps.microsoft.com/detail/9np83lwlpz9k) from the Microsoft Store (or
  iTunes): it brings *Apple Mobile Device Support*, the Windows service that talks to the device.
- An Apple ID. A free one works, with Apple's limits (see [Limitations](#limitations)).
- An Xcode `.xip` downloaded from [Apple](https://developer.apple.com/download/all/?q=Xcode),
  needed once to extract the iOS SDK (the Mac is not needed, only the file).
- A USB cable for the device.
- For the Code view, the Microsoft Edge WebView2 runtime (part of Windows 11 and of an up-to-date
  Windows 10). Without it, files open in VS Code or the editor set in Settings.

## Getting started

1. Download `iOSDevSetup.exe` from the releases page, or [build it](#building-from-source). It isn't
   signed: the first time, Windows SmartScreen may say it protected your PC; choose **More info** >
   **Run anyway**. With Windows' Smart App Control on, unsigned apps are blocked without that choice.
   To check the download, compare `(Get-FileHash .\iOSDevSetup.exe).Hash` in PowerShell with the
   release's `iOSDevSetup.exe.sha256` (the same letters and digits, in any case).
2. Run it and work down the **Environment** checklist until everything is green.
3. Plug in your device, unlock it, and tap **Trust** if it asks. The device menu in the toolbar
   shows it as connected.
4. Sign in with your Apple ID (toolbar, top right).
5. **File > New project** (or **Open folder** for an existing xtool project: a Swift package with an
   `xtool.yml`; see [xtool's guide](https://xtool.sh/documentation/xtool/first-app)), then press
   **F5**. Edit the code in your editor and press F5 again.
6. First time on the device:
   - turn on **Settings > Privacy & Security > Developer Mode** (the option appears once an app
     from this PC is installed) and restart;
   - trust your Apple ID in **Settings > General > VPN & Device Management**.

## Documentation

- [User guide](docs/user-guide.md): the window, view by view, and every keyboard shortcut.
- [Command line](docs/cli.md): `iOSDevSetup.exe build|run|test|...` for scripts and AI agents, with
  the exit codes and the call that works in each shell. For an agent, paste its
  [AGENTS.md block](docs/cli.md#for-your-projects-agentsmd-or-claudemd) into your project.
- [How it works](docs/how-it-works.md): what happens behind each button.
- [Contributing](CONTRIBUTING.md): building, testing and changing iOS Dev Setup itself.

## How it works

xtool and the iOS SDK run in WSL. The device stays on Windows, owned by Apple Mobile Device
Service. While iOS Dev Setup runs, a small bridge lets WSL reach that service: tools in WSL
(xtool, libimobiledevice) talk to the usual `/var/run/usbmuxd` socket, and each connection is
carried to the service on Windows. No administrator rights, firewall rule or WSL networking change
is needed.

Passing the device into WSL with usbipd is **not** used: it stalls the device's USB link as soon as an
app install starts (see [xtool#19](https://github.com/xtool-org/xtool/issues/19)).

After installing, the app is opened on the device with
[pymobiledevice3](https://github.com/doronz88/pymobiledevice3) (xtool only installs). Since iOS 17
this needs a developer disk image signed by Apple for your device, mounted once per device restart.
pymobiledevice3 also lists and uninstalls apps, takes screenshots, copies crash reports and
streams the log of one process.

Errors in the Issues list come from the build output (`file:line:col: error: ...`); paths printed
in WSL (`/mnt/c/...`) are turned back into Windows paths before the editor opens them.

A project can also live inside Ubuntu (open `\\wsl.localhost\Ubuntu\home\you\MyApp`), which builds
faster: a small app took 12 s from clean instead of 35 s in a Windows folder, and 4 s instead of 6 s
after a change. Windows reports no file changes made there, so the explorer and the Code view look
again when the window comes back to the front (or press Refresh in the explorer).

Details, including the bridge protocol: [docs/how-it-works.md](docs/how-it-works.md).

## Limitations

- **Free Apple ID**: installed apps stop opening after 7 days (build and run again to renew), and
  Apple limits how many apps and app IDs you can register per week.
- **Capabilities** are registered with Apple by xtool when it signs. With a free Apple ID, the paid
  ones (push notifications, associated domains, Siri, Sign in with Apple...) are left out of the app
  without an error, and an app can have one App Group. App Group IDs are renamed like the bundle ID
  (`group.com.you.shared` becomes `group.XTL-….com.you.shared`), keychain access groups are replaced
  by the app's own, and Access Wi-Fi information and Increased memory limit can't be set up. The
  Signing tab marks each one, and Run and Export .ipa list the problems in Issues first.
- **Development signing only**: no ad hoc, App Store or TestFlight distribution (see
  [Publishing on the App Store](#publishing-on-the-app-store)).
- **Keep the app open** while you use xtool from a terminal: the bridge to the device lives in it.
- No Simulator: apps run on a real device only.
- No debugger yet: breakpoints need `debugserver` on the device, which Apple only offers to Xcode
  on iOS 17 and later. Use `Logger`/`os_log` and the Device log, the Console for `print()`, the
  Monitor and crash reports instead.
- Tests run on Linux in WSL: only code that doesn't need UIKit or SwiftUI can be tested.
- One device at a time.
- No SwiftUI previews or Interface Builder (they need macOS).
- The **device screen** needs iOS 27 or later and a PC that can decode HEVC video in hardware.
- What xtool supports is what you can build: Swift packages (SwiftUI or UIKit), no Xcode projects.
- The Code view is for quick fixes: no code completion, go to definition or refactoring (that needs
  a Swift language server). Use **Open in VS Code** for real editing sessions.

## Publishing on the App Store

*Last checked: 2026-12-11, with xtool 1.24.0 (the version iOS Dev Setup installs) and the 2.0.0
betas.*

An app built here can't be uploaded to App Store Connect yet. What released xtool lacks, from its
issue tracker ([#117](https://github.com/xtool-org/xtool/issues/117) and the pull requests linked
there):

- **The icon in an asset catalog** (`Assets.car`), which the App Store requires: xtool copies the
  `iconPath` PNG as it is. Compiling catalogs on Linux is being built
  ([AssetKit](https://github.com/xtool-org/AssetKit)), unreleased; the 2.0 betas still fail on them
  ([#502](https://github.com/xtool-org/xtool/issues/502)). This is also why dark and tinted
  icons aren't possible: iOS makes them from the single icon.
- **Distribution signing** with an App Store certificate and profile: only development signing
  (open pull request [#326](https://github.com/xtool-org/xtool/pull/326)).
- **The build information Apple checks** (`DTPlatformName`, `DTSDKName`, `DTXcode`... in
  `Info.plist`); without it the upload fails with "Unsupported SDK or Xcode version"
  ([#323](https://github.com/xtool-org/xtool/pull/323)).
- **An upload command**: Transporter and `altool` are Mac-only
  ([#327](https://github.com/xtool-org/xtool/pull/327) adds `xtool upload`).

People have published from Linux with those pull requests merged into a fork; that isn't released
or supported. Until a release includes them, finish on a Mac, as below. To hear about it, watch
xtool's releases on GitHub (**Watch > Custom > Releases**).

### Releasing on the App Store, from a Mac

You need a paid [Apple Developer Program](https://developer.apple.com/programs/) membership (a
free Apple ID can't publish) and a Mac with Xcode, borrowed or rented in the cloud.

1. **On Windows**: build, test and run the app on your device here. In **Project > General**, set
   the bundle ID you'll publish under, the version (`1.0.0`) and the build number (raise it for each
   upload). Commit and push the project.
2. **In [App Store Connect](https://appstoreconnect.apple.com)**: **Apps > + > New App**, with that
   bundle ID (register it under Certificates, Identifiers & Profiles if it isn't listed), a name,
   the primary language and a SKU.
3. **On the Mac**: clone the project, install xtool (see
   [its README](https://github.com/xtool-org/xtool)), and in
   the project folder run:

   ```bash
   xtool dev generate-xcode-project
   open xtool/*.xcworkspace
   ```

   It writes an Xcode workspace for the package in the project's `xtool` folder.
4. **In Xcode**:
   - Add an asset catalog to the app target (**File > New > File > Asset Catalog**) with an
     **App Icon** set, and drop your 1024 × 1024 PNG into it. Dark and tinted variants are optional
     here. In the target's **General** tab, choose it as the App Icon.
   - In **Signing & Capabilities**, choose your team and keep **Automatically manage signing** on;
     Xcode makes the distribution certificate and profile.
   - Pick **Any iOS Device (arm64)** as the destination, then **Product > Archive**.
   - In the Organizer that opens: **Distribute App > App Store Connect > Upload**.
5. **In App Store Connect**: once the build is processed (minutes to an hour), test it with
   **TestFlight**, then fill in the app's page (screenshots, description, privacy answers, age
   rating), pick the build, and **Submit for Review**.

Steps 3 and 4 were checked only as far as `xtool dev generate-xcode-project` writing the workspace;
the rest is Xcode's usual flow. The `xtool` folder is build output (Clean build folder deletes it):
generate it again on the Mac whenever the project changes.

## Privacy

- Your Apple ID password is typed into xtool's sign-in over a pipe. It is never put on a command line,
  logged or saved. xtool keeps its own session token in WSL (`~/.config/xtool`).
- Sign-in goes through xtool, which contacts Apple and an *anisette* server (which provides the
  device identity Apple's sign-in expects). See xtool's documentation for details.
- To open apps on the device, pymobiledevice3 downloads Apple's developer disk image from its
  [DeveloperDiskImage](https://github.com/doronz88/DeveloperDiskImage) repository and asks Apple's
  signing server to sign it for your device, as Xcode does. That request contains the device's
  identifiers (ECID, chip and board IDs, a nonce). It happens once per device restart, only when
  you build and run with Developer Mode on.
- Screenshots (Pictures\iOS Dev Setup) and crash reports (`%LOCALAPPDATA%\iOSDevSetup\crashes`)
  are copied to your PC only.
- iOS Dev Setup itself sends nothing else anywhere. Its settings (including the recent projects
  list) and `errors.log` are in `%LOCALAPPDATA%\iOSDevSetup`.

## Troubleshooting

| Symptom | What to do |
|---|---|
| Device menu says **Wrong driver** | A generic USB driver (e.g. from Zadig) hides the device from Apple's service. Click **Restore driver** (asks for administrator rights). |
| **Service stopped** | Click **Start service** (asks for administrator rights). |
| **Not trusted** | Unlock the device, click **Pair**, tap **Trust** on the device. |
| **In WSL** | The device is still passed through with usbipd. Click **Move to Windows**. |
| Sign-in fails with HTTP 503 | Apple sometimes refuses sign-ins from unofficial tools for a while. Wait a few minutes and try again; update xtool from Setup if it persists. |
| App installed but doesn't open | Turn on Developer Mode and trust your Apple ID on the device (see *Getting started*). The activity area and the Project view say why it couldn't be opened. |
| Double-clicking an issue opens Notepad | VS Code wasn't found. Install it, or choose your editor in **Settings > Code editor**. |
| Install stays at **Installing 86%** or **0%** | iOS won't replace an app opened from the PC, or one whose extension runs (a screen broadcast, for example). The app closes them before installing; if you installed from a terminal, close the app or stop its broadcast on the device. |

## Building from source

Needs the .NET 10 SDK (pinned in [`global.json`](global.json)).

```powershell
dotnet publish windows/IosDevSetup/IosDevSetup.csproj -c Release -o out/publish
```

Output: `out/publish/iOSDevSetup.exe`, a single trimmed, self-contained file (.NET + Windows App SDK).
The first build downloads the [Monaco editor](https://github.com/microsoft/monaco-editor) package
from npm (checked against its published hash) for the Code view; later builds reuse it.
Open `IosDevSetup.slnx` in Visual Studio or Rider for development.

On GitHub: **Actions > Build > Run workflow** builds it the same way on a clean Windows machine, after
running the tests ([`.github/workflows/build.yml`](.github/workflows/build.yml)). Leave the version
empty to get the exe and its SHA-256 checksum as a download on the run's page (kept 30 days). Give a
version such as `1.2.0` to stamp the exe with it and publish the release `v1.2.0` at the commit built;
a version that already has a tag is refused.

Tests (the build output parser and the WSL path mapping, which need no Windows UI):

```powershell
dotnet test windows/IosDevSetup.Tests
```

Notes for contributors:

- Trimming: use `x:Bind` only, source-generated JSON and regex, and keep `CsWinRTAotOptimizerEnabled`
  and `AllowUnsafeBlocks` (without them the trimmed exe crashes binding an `ObservableCollection`).
  Classes bound to XAML that implement WinRT interfaces must be `partial`.
- The WSL helpers in `windows/IosDevSetup/Scripts/` are embedded in the exe; keep them LF
  (enforced by `.gitattributes`).
- To try the sign-in dialog without an Apple account, set `IOSDEVSETUP_XTOOL` to the WSL path of a
  script that imitates xtool's prompts before starting the exe.
- To try a build next to the copy you use, start it with `IOSDEVSETUP_DATA` set to another folder
  (its own settings and logs) and `IOSDEVSETUP_NO_BRIDGE=1` (it uses the running copy's link to the
  device instead of taking it over).
- For screenshots, also set `IOSDEVSETUP_SCREENSHOTS=1`: the window then shows `you@example.com`,
  team `ABCDE12345`, "iPad" and `C:\Users\you` in place of your Apple ID, team, device name, UDID
  and user folder (the commands still use the real values). The ones in `docs/images` were taken
  this way with a small sample project.

## Project layout

```
windows/IosDevSetup/   Windows app (WinUI 3, .NET 10)
  Program              Entry point: command line, single instance, then the window
  MainWindow           IDE shell: menus, toolbar, views, explorer, panel, status bar, commands
  Pages/               Project, Screen, Device, Environment (SetupPage), Settings
  Controls/            Explorer, Issues, Tests, Device log, Console, Crashes, Monitor, Code view
                       (EditorView), device and Apple ID menus, console, splitter
  Editor/              The Code view's page (HTML, CSS, script around Monaco)
  Services/Editor/     Code view without UI: reading and saving text files, open rules, messages
                       to and from the page, squiggles, changes on disk (unit tested)
  Dialogs/             Apple ID sign-in, new project
  Services/            Build service, workspace, project config, editor launcher, VS Code setup,
                       command line server, status checks, actions, WSL and process helpers,
                       usbmux bridge
  Services/Parsing/    Parsers without UI (build issues, test results, device log, crash reports,
                       plists, Package.swift), unit tested
  Scripts/             Helpers run inside WSL (status, install, open/close apps, device tools,
                       usbmux-bridge.py)
windows/IosDevSetup.Tests/  Unit tests for the parts without UI
docs/                  How it works
```

## Contributing

Issues and pull requests are welcome: [CONTRIBUTING.md](CONTRIBUTING.md) explains how to build,
test and change the app. Please describe your Windows version, device model and iOS version
when reporting device problems, and leave out personal data (device names, UDIDs, Apple IDs)
from logs and screenshots.

## Credits

- [xtool](https://github.com/xtool-org/xtool) by Kabir Oberai: builds, signs and installs iOS apps on Linux.
- [libimobiledevice](https://libimobiledevice.org): talks to iOS devices from WSL.
- [pymobiledevice3](https://github.com/doronz88/pymobiledevice3) by doronz88: opens apps on the
  device (developer disk image, iOS 17 tunnel).
- [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) / WinUI 3.
- [Monaco Editor](https://github.com/microsoft/monaco-editor) by Microsoft (MIT license): the text
  editor in the Code view, shown with WebView2. Its license and third-party notices ship in the
  exe and are extracted with the editor's files.

## License

[MIT](LICENSE)
