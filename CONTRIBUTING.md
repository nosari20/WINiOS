# Contributing

For people and AI agents changing iOS Dev Setup itself. To use it, see the
[README](README.md), the [user guide](docs/user-guide.md) and the [command line](docs/cli.md);
[how-it-works.md](docs/how-it-works.md) explains the internals this page refers to.

## Setup

- Windows 10 (2004 or later) or 11, x64, and the .NET 10 SDK pinned in [`global.json`](global.json).
- Visual Studio or Rider are optional: `IosDevSetup.slnx` opens in both, and the `dotnet` commands
  below are enough.
- To try the app for real: WSL with Ubuntu, and the tools its Environment checklist installs. An
  iPhone or iPad is needed only for what runs on a device (Run, the screen, the device log).

## Build, run, test

```powershell
dotnet build windows/IosDevSetup/IosDevSetup.csproj          # Debug, in bin/Debug/.../win-x64
dotnet test windows/IosDevSetup.Tests                        # the tests (no window, no WSL, no device)
dotnet publish windows/IosDevSetup/IosDevSetup.csproj -c Release -o out/publish   # the single exe
```

The first build downloads the Monaco editor and xterm.js from npm and checks them against their
published hashes; later builds reuse them from `obj`.

The test project compiles the app's files that have no UI directly (see
`IosDevSetup.Tests.csproj`): everything in `Services/Parsing`, and a few files named one by one.
Code that needs WinUI isn't tested by it.

## Where things are

| Folder | What's there |
|---|---|
| `windows/IosDevSetup/Program.cs` | Entry point: the command line, single instance, then the window |
| `MainWindow.xaml(.cs)` | The IDE shell: menus, toolbar, views, panel, status bar; the command list (`BuildCommandList`) and what each command does (`RunCommandCoreAsync`) |
| `Pages/`, `Controls/`, `Dialogs/` | Views, panel tabs and menus, dialogs |
| `Services/` | Builds and runs (`BuildService`, `Actions`), WSL (`Wsl`), the command line (`CommandLine`, `CommandServer`, `CommandChannel`), settings (`AppSettings`), the USB bridge |
| `Services/Parsing/` | Logic without UI: parsers, plists, key chords, paths. Unit tested |
| `Services/Editor`, `Services/Screen`, `Services/Terminal` | The Code view, device screen and terminal without their UI. Unit tested |
| `Scripts/` | bash and Python run inside WSL, embedded in the exe and written out when used |
| `Editor/`, `Screen/`, `Terminal/` | The web pages shown in WebView2, embedded in the exe |
| `windows/IosDevSetup.Tests/` | xUnit tests |
| `docs/` | User docs; `docs/design/` holds each feature's design and plan |

## Rules of the code

- **Logic goes where it can be tested.** Parsing, rules and text building belong in
  `Services/Parsing` (or another folder the tests compile) as plain C#, with tests; UI code calls
  them and stays thin.
- **Commands in WSL** go through `Wsl.RunAsync` / `Wsl.CaptureAsync`, which start `bash -lc` with
  `wsl.exe -e`, so the command is parsed once. Quote every value with `Wsl.Quote`.
- **Scripts** in `Scripts/` keep LF line endings (`.gitattributes`); they're embedded resources.
- **Settings** are properties of `AppSettings` (per project: `ProjectPrefs`) with a default, so that
  settings written by an older version still load. Add a test when you add one.
- **No secrets on a command line or in a log**: the Apple ID password goes to xtool over its
  standard input.
- **No personal data** in commits, tests, logs you paste or screenshots: device names, UDIDs,
  Apple IDs, team IDs, Windows user names and paths. Use placeholders (`C:\src\MyApp`,
  `com.example.myapp`).
- **Text in the UI** is plain and short, says what happened and what to do, in sentence case.

## Adding things

- **A command**: an id and title in `BuildCommandList` (the palette lists it), a `case` in
  `RunCommandCoreAsync`, and a menu item in `MainWindow.xaml` with `Tag="<id>"` if it belongs in a
  menu.
- **A keyboard shortcut**: a line in `Keybindings.Defaults` (`Services/Parsing/KeyChord.cs`) and a
  row in the [user guide's table](docs/user-guide.md#keyboard-shortcuts). `DocsTests` fails until
  both agree.
- **A command-line command**: `CommandChannel.Commands`, its handling in `RunCommandCoreAsync`, a
  line in `CommandChannel.Usage` (the `--help` text) and a row in [cli.md](docs/cli.md). Again,
  `DocsTests` checks the help and the doc.
- **A setting**: a property in `AppSettings`, its control in `Pages/SettingsPage.xaml`, a line in
  the user guide's Settings section.

## Trying a change without disturbing your own copy

A second copy of the app can run next to the one you use, from your Debug build:

| Variable | Effect |
|---|---|
| `IOSDEVSETUP_DATA=<folder>` | Its own data folder: settings, logs, and its own single-instance pipe, so the command line reaches it only with the same variable |
| `IOSDEVSETUP_NO_BRIDGE=1` | Uses the USB bridge of the copy already running instead of starting another |
| `IOSDEVSETUP_SCREENSHOTS=1` | Screenshot mode: placeholders instead of your Apple ID, team, device name and paths |
| `IOSDEVSETUP_EDITOR_TEST=1` | Lets the command-line pipe drive the Code view (for scripted editor tests) |
| `IOSDEVSETUP_XTOOL=<WSL path>` | Runs that program instead of xtool for the sign-in dialog |

```powershell
$env:IOSDEVSETUP_DATA = "$env:TEMP\iosdevsetup-try"; $env:IOSDEVSETUP_NO_BRIDGE = "1"
& windows\IosDevSetup\bin\Debug\net10.0-windows10.0.26100.0\win-x64\iOSDevSetup.exe
```

The command line, started with the same variables, then drives that copy (see [cli.md](docs/cli.md)).
UI Automation (`UIAutomationClient` in PowerShell) can read and click the window without taking
the keyboard. Take README images in screenshot mode only.

## Docs

`README.md` is the overview, [user-guide.md](docs/user-guide.md) the window, [cli.md](docs/cli.md)
the command line, [how-it-works.md](docs/how-it-works.md) the internals. Change the page your change
affects in the same commit. `DocsTests` checks the shortcut table, the `--help` text, `cli.md`'s
tables and every relative link.

## Releasing

On GitHub, **Actions > Build > Run workflow** builds and tests on a clean Windows machine. With a
version such as `1.2.0` it also publishes the release `v1.2.0` with the exe and its SHA-256
checksum (see [Building from source](README.md#building-from-source)).

## Reporting problems

Describe your Windows version, device model and iOS version for device problems, and leave
personal data (device names, UDIDs, Apple IDs) out of logs and screenshots.
