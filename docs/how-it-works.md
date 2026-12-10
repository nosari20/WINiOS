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
  `Scripts/wsl-install.sh`. xtool extracts the iOS SDK from an Xcode `.xip`.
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

## Device tools

`Scripts/device-tools.sh` wraps more of pymobiledevice3 for the Device view, through the same
bridge: `apps` (the apps you installed, as `bundle ID<TAB>name<TAB>version` lines), `uninstall`,
`crashes` (copies crash reports into a Windows folder, optionally only those whose name matches
the project's process) and `screenshot` (needs the developer disk image, like opening an app).

The Device log follows the app and its extensions with `pymobiledevice3 syslog live --regex`, keeping
lines whose process name starts with the product name (a broadcast extension runs as
`<Product>Broadcast`), or the whole device with `idevicesyslog`. iOS sends `os_log`, `Logger` and
`NSLog` messages there; an app's standard output (`print`) goes nowhere unless a debugger is attached.

## The IDE shell

Every command (Run, Build, Clean, Open folder, Show issues...) has an id in `MainWindow.xaml.cs` and
runs through one method, whether it comes from a menu, a toolbar button, a keyboard shortcut or
the command palette.

- `Services/BuildService.cs` runs one project command at a time (build, run, export, clean, open
  or close the app) in this order for Run: Apple ID check, `EnsureDeviceAsync`, `launch-app.sh
  stop`, `xtool dev run`, `launch-app.sh launch`, and one retry after signing in again if xtool
  says the session expired. Its output goes to the Build channel of the Output panel.
- `Services/IssueParser.cs` reads that output line by line. Swift prints diagnostics as
  `/mnt/c/.../File.swift:6:9: error: message` (with a source excerpt below, which is skipped);
  xtool and the linker print `error: ...` without a location. Summaries of errors already listed
  (`... failed with a nonzero exit code`, `Build failed`) are left out, duplicates are dropped and
  `note:` lines are attached to the issue above. `Services/PathMap.cs` turns `/mnt/c/...` into
  `C:\...` and other Linux paths into `\\wsl.localhost\<distro>\...`.
- `Services/EditorLauncher.cs` opens a file at a line: VS Code (`--goto file:line:col`), found in
  its usual install folders or through `code.cmd` on PATH, or the program chosen in Settings. It
  starts the program with an argument list, never through a shell; without an editor a file opens
  in Notepad, because the path comes from build output and could name a program.
- `Services/Workspace.cs` keeps the open project and the recent list (in `settings.json`).
- The explorer (`Controls/ProjectExplorer`) reads folders when they are expanded and follows the
  disk with a `FileSystemWatcher`, ignoring build output (`.build`, `xtool`) so a build doesn't
  refresh it.

## Screen

The **Screen** page shows frames from [ScreenCast](../ios/ScreenCast), an iOS app with a ReplayKit
broadcast upload extension. During a broadcast iOS hands the extension every screen frame; it
encodes JPEGs and serves them on TCP port 52525, on the device's loopback interface only.

The PC reaches that port the way `iproxy` does: `Services/Usbmux.cs` sends usbmux `ListDevices`
and then `Connect` (device ID, port) to Apple Mobile Device Service on `127.0.0.1:27015`, and the
socket then carries the device's TCP stream. This doesn't go through WSL or the bridge.
`ScreenCastClient.cs` retries every 1.5 s, so it connects as soon as the broadcast starts. The page
decodes off the UI thread and only shows the newest frame.

```
ScreenCast extension ──loopback:52525──► usbmux ══ USB ══► Apple Mobile Device Service ──► Screen page
```

Why a broadcast: iOS gives other apps' screens only to ReplayKit broadcast extensions. macOS's
QuickTime uses a hidden USB configuration of the device instead, which Apple's Windows driver
doesn't expose.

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
