# User guide

How to use the iOS Dev Setup window. [Getting started](../README.md#getting-started) covers the
first launch; [cli.md](cli.md) covers the command line; [how-it-works.md](how-it-works.md)
explains what happens behind each button.

## The window

```
┌ Menus ─────────────────────────────────────────────────────────────────────────────┐
│ Toolbar: Run · Stop · Build │ project · Debug/Release │ device ▾ │ activity │ account ▾ │
├──────────┬─────────────────────────────────────────────────────────┬───────────────┤
│ Explorer │ View: Project · Screen · Device · Environment · Code ·   │ Device screen │
│          │       Settings                                          │ (Ctrl+Shift+D)│
│          ├─────────────────────────────────────────────────────────┤               │
│          │ Panel: Output · Issues · Tests · Device log · Console ·  │               │
│          │        Crashes · Monitor · Terminal                     │               │
├──────────┴─────────────────────────────────────────────────────────┴───────────────┤
│ Status bar: issues · last test run · environment · sign-in days left              │
└────────────────────────────────────────────────────────────────────────────────────┘
```

Every area can be shown or hidden (View menu), and the splitters between them dragged. F6 moves the
keyboard focus to the next area.

## Toolbar

- **Run** (F5) builds, installs and opens the app on the device, closing the old one first. **Stop**
  (Shift+F5) stops a build, a run or tests. **Build** (Ctrl+B) only builds.
- **Project and scheme**: the open project, and **Debug** or **Release** for every build.
- **Device menu**: the device's state (connected, needs pairing, locked...) and the one action that
  fixes it, such as **Pair (Trust this computer)** or **Restart connection**; **Device details,
  apps and tools** opens the Device view.
- **Activity**: what is running and how far it got, like Xcode's.
- **Account menu**: **Sign in** with an Apple ID (with the two-factor code and the team choice),
  **Sign out**. A free Apple ID works; apps it signs run for 7 days, counted down in the status bar.

## Explorer

The project's files, without build output, following changes on disk. Double-click opens a file in
the Code view. Right-click makes a new file or folder, renames (F2) or deletes (Del, to the Recycle
Bin). **Refresh**, **Collapse all**, and **Open the project in the editor** sit at the top.

## Views

Switch with Ctrl+1 to Ctrl+5 and Ctrl+, (settings), or the menus: Project, Environment and Code in
View, Screen and Device and apps in Device, Settings in File.

### Project (Ctrl+1)

Without a project: **New project...**, **Open folder...** and the recent projects. With one, the
project's settings, saved to `xtool.yml`, `Info.plist` and `Package.swift` without editing them by
hand (**Save** or **Revert** at the bottom):

- **Overview**: bundle ID, version, minimum iOS, extensions, who signs it, and the last command.
- **General**: bundle ID, display name, version and build, minimum iOS, icon (a 1024 × 1024 PNG;
  xtool makes the other sizes).
- **Info and permissions**: orientations for iPhone and iPad, permission texts, URL schemes.
- **Signing**: capabilities (entitlements). Most need a paid developer account.
- **Packages**: Swift packages, **Resolve**, **Update**, **Edit Package.swift**.
- **Run options**, kept for this project in iOS Dev Setup's settings: launch arguments, environment
  variables, a **Managed app configuration (MDM)** plist passed to the app on each launch, and
  scripts to run before and after building.

![The project's Info and permissions tab](images/project-settings.png)

**New project...** (File menu, Ctrl+Shift+N) asks for a name, a bundle ID (your own, not
`com.example...`), a template and git, then makes the project with xtool and opens it. Two choices
at the top:

- **In a new folder**: the project goes in a new folder named after it, in **Location**.
- **In this folder**: the project goes in the folder open now, when it is empty or a fresh clone
  (only `.git`, `README`, `LICENSE`, `.gitignore`, `.gitattributes`, `.github`, `.vscode`,
  `docs`). Those files stay; `.gitignore` gets the build folders' lines it lacks. The name starts
  as the folder's.

Opening such a folder (**Open folder...**, or `iOSDevSetup.exe <folder>`) shows a notice, **Not an
xtool project**, with **Make it an iOS project...**: it opens New project with **In this folder**
chosen. The command line does the same with `new` and `init` ([Command line](cli.md#making-a-project-new-and-init)).

### Screen (Ctrl+2)

The live device screen over the USB cable (iOS 27 or later). Click and drag to touch, type to send
keys; **Home**, **Lock**, a screenshot (saved in `Pictures\iOS Dev Setup`) and **Open in its own
window**. Ctrl+Shift+D shows the same screen at the right of any view.

![The Screen page](images/device-screen.png)

### Device and apps (Ctrl+3)

The device's state with **Check again**, **Pair (Trust this computer)**, **Restart connection**,
**Start Apple service**; **Take a screenshot**; **Get crash reports**; and **Installed apps**
(the ones you installed, or **Show all**) with **Open**, **Close** and **Uninstall...**.

### Environment (Ctrl+4)

The one-time setup as a checklist: WSL, Swift and xtool, Apple Mobile Device Support, the iOS SDK
from an Xcode `.xip`, the Apple ID, trusting the device, Developer Mode, a first app. Each line has
the button that fixes it; **Check again** reruns the checks. It opens by itself on first run.

![The Environment checklist](images/environment.png)

### Code (Ctrl+5)

A small editor for fixing what a build or a test found: tabs, Swift highlighting, the build's
errors and failed tests underlined, find and replace, undo. Ctrl+S saves (keeping the file's
encoding and line endings), Ctrl+Shift+S saves all, Ctrl+W closes the tab, Ctrl+Tab moves between
tabs, Ctrl+P opens a project file by name. Ctrl+= and Ctrl+- change the font size.

Build, Run and Test save first, and closing asks about unsaved changes. A file changed on disk by
another program is reloaded; if it also has unsaved edits, you choose **Reload**, **Keep mine** or
**Compare**. Files outside the project and build output open read-only. **Open in VS Code**
(Alt+Shift+O) continues there at the same line.

![The Code view after a failed build](images/quick-edit.png)

### Settings (Ctrl+,)

- **Code editor**: the program that opens files (**Choose program...**, **Use VS Code**), whether
  files open in the built-in editor or in that program, and how VS Code opens projects (with the
  WSL extension, automatically, or on Windows).
- **Run**: follow the device log, open the app with its console, build when a Swift file is saved
  (errors reach Issues a few seconds after saving in your editor), and **Let the command line touch
  the device**: on (the default), `tap`, `swipe`, `type` and `press` act on the device's screen
  ([Command line](cli.md#touch-tap-swipe-type-press)); off, they return 5.
- **Notifications** when a build, test or run ends while the window is in the background.
- **Appearance**: theme (Windows setting, light, dark), compact mode, the editor's font size.
- **WSL distribution** that holds the build tools, the Xcode SDK, the data folder, and versions.

## Panel

Below the view: Ctrl+J shows or hides it. The tab is chosen with the shortcuts below or the View
menu.

- **Output** (Ctrl+Shift+U): each command's full output, per channel (**Show output from**).
- **Issues** (Ctrl+Shift+M): compiler errors and warnings with file and line. Double-click, or F8
  and Shift+F8, opens each at its line in the Code view.
- **Tests** (Ctrl+U runs them): results per test, the values behind a failed expectation, **Run
  all**, **Run failed**, a filter and **Failed only**. Double-click opens a failure at its line.
  Tests run with `swift test` in WSL, so code that needs UIKit or SwiftUI can't be tested there.
- **Device log** (Ctrl+Shift+Y): your app's and its extensions' log (os_log, Logger, NSLog), started
  by Run. **Only my app** or **All processes**, level chips (Debug to Fault), a text filter (`!text`
  hides lines), an image filter, pause, follow, copy and save. While a command-line `run` or `launch`
  streams it, the tab says "for the command line" and its **Stop** stops that stream too.
- **Console** (Ctrl+Shift+C): with **Open the app with its console on Run** checked, Run attaches the
  app here: its `print()` output, and whether it crashed or quit. **Detach** lets it run alone.
- **Crashes**: crash reports from the device (**Get from device**), for this app or all; the line of
  your code where it crashed, looked up with lldb in the last build; **Open the .ips file**.
- **Monitor**: your app's CPU (100% = one core), memory, threads and disk while it runs, with the
  peak memory.
- **Terminal** (`` Ctrl+` ``): PowerShell and bash (WSL) tabs that start in the project folder.
  The Terminal menu also opens them in their own window.

![The Tests panel](images/tests.png)

## Menus and the command palette

- **File**: new project, open folder, open recent, close project, save, open in editor, set up VS
  Code for this project (tasks for Ctrl+Shift+B in VS Code, the WSL extension), reveal in File
  Explorer, settings.
- **Product**: run, build, test, stop, export a signed `.ipa`, clean the build folder, open or close
  the app on the device, next and previous issue, project settings.
- **Device**: device and apps, the screen (also in its own window), a screenshot, crash reports,
  restart the connection, pair.
- **View**: all commands, the Project, Environment and Code views, and each area and panel tab.
- **Terminal**: new PowerShell or bash tab, or a window of either in the project folder.
- **Help**: the keyboard shortcuts, `keybindings.json`, the data folder (settings and logs), about.

**All commands** (Ctrl+Shift+P or F1) lists every command with its shortcut; typing also finds
recent projects and project files.

![The command palette](images/command-palette.png)

## Keyboard shortcuts

| Keys | Command | Id (for `keybindings.json`) |
|---|---|---|
| `F5`, `Ctrl+R` | Run | `run` |
| `Shift+F5`, `Ctrl+.` | Stop | `stop` |
| `Ctrl+B`, `Ctrl+Shift+B` | Build | `build` |
| `Ctrl+U` | Test | `test` |
| `Ctrl+Shift+K` | Clean build folder | `clean` |
| `F8` | Next issue | `next-issue` |
| `Shift+F8` | Previous issue | `prev-issue` |
| `Ctrl+Shift+N` | New project | `new-project` |
| `Ctrl+O` | Open folder | `open-folder` |
| `Ctrl+Shift+O` | Open in editor | `editor` |
| `Ctrl+Shift+P`, `F1` | All commands | `palette` |
| `Ctrl+P` | Go to a project file | `go-to-file` |
| `Ctrl+Shift+E` | Show or hide the explorer | `toggle-explorer` |
| `Ctrl+J` | Show or hide the panel | `toggle-panel` |
| `` Ctrl+` `` | Show or hide the terminal | `toggle-terminal` |
| `Ctrl+Shift+D` | Show or hide the device screen | `toggle-device` |
| `Ctrl+Shift+U` | Output | `show-output` |
| `Ctrl+Shift+M` | Issues | `show-issues` |
| `Ctrl+Shift+Y` | Device log | `show-log` |
| `Ctrl+Shift+C` | Console | `show-console` |
| `Ctrl+1` | Project view | `view:project` |
| `Ctrl+2` | Screen view | `view:screen` |
| `Ctrl+3` | Device and apps view | `view:device` |
| `Ctrl+4` | Environment view | `view:environment` |
| `Ctrl+5` | Code view | `view:code` |
| `Ctrl+,` | Settings | `view:settings` |
| `Ctrl+S` | Save | `save` |
| `Ctrl+Shift+S` | Save all | `save-all` |
| `Ctrl+W` | Close tab | `close-tab` |
| `Ctrl+Tab` | Next tab | `next-tab` |
| `Ctrl+Shift+Tab` | Previous tab | `prev-tab` |
| `Alt+Shift+O` | Open in VS Code (or your editor) | `open-external` |
| `F6` | Focus the next area | `focus-next-area` |

In the explorer, F2 renames and Del deletes; in the Code view, Ctrl+= and Ctrl+- change the font
size and the editor's own keys (find, replace, undo) work as in VS Code.

### Changing them

**Help > Edit keyboard shortcuts** opens `keybindings.json` in the data folder: a list of
`{ "key": ..., "command": ... }`. A line adds or replaces a key; an empty command removes a built-in
one. Ids are those above and the other commands of the palette; lines that can't be used are named
in a notice.

```json
[
  { "key": "Ctrl+Shift+R", "command": "run" },
  { "key": "Ctrl+R", "command": "" }
]
```

## Where things are kept

**Help > Open the data folder** shows it: settings (per project too: run options, the device log
filters), `keybindings.json`, logs. Besides the build output (`.build`, `xtool`), the project
folder changes only when you save in the Project or Code view, use the explorer, or set up VS
Code (`.vscode`, and a line in `.gitignore`).
