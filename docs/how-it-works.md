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
