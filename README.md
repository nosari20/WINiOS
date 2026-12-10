# iOS Dev Setup

Build iOS apps on Windows and run them on a real iPhone or iPad, without a Mac.

iOS Dev Setup is a single Windows app (one `.exe`, nothing to install) that sets up and drives
[xtool](https://github.com/xtool-org/xtool) in WSL: it installs the toolchain, signs you in with
your Apple ID, connects your device over USB, and builds, signs and installs your app on it.

> Not affiliated with Apple. iPhone, iPad and Xcode are trademarks of Apple Inc.

## Features

- **Guided setup**: a checklist of the one-time prerequisites (WSL, Swift and xtool, Apple Mobile
  Device Support, the iOS SDK from an Xcode `.xip`), each with a button that fixes it.
- **Device and Apple ID at a glance**: a status bar on every page shows the device (connected,
  not trusted, Developer Mode off...) and the signed-in Apple ID, with the next action to take.
- **Built-in Apple ID sign-in**, including the two-factor code and team choice. A free Apple ID works.
- **Build & Run**: build, sign, install and open an xtool project on the device; build only;
  export a signed `.ipa`. Edits the bundle ID in `xtool.yml` for you.
- **Device log**: live device log, filtered by your app.
- **Screen**: live view of the device screen over the USB cable, with screenshots, sent by the
  companion app [ScreenCast](ios/ScreenCast) (installed from the same page).

## Requirements

- Windows 10 (2004 or later) or Windows 11, x64.
- WSL 2. The app installs Ubuntu for you if needed.
- [Apple Devices](https://apps.microsoft.com/detail/9np83lwlpz9k) from the Microsoft Store (or
  iTunes): it brings *Apple Mobile Device Support*, the Windows service that talks to the device.
- An Apple ID. A free one works, with Apple's limits (see [Limitations](#limitations)).
- An Xcode `.xip` downloaded from [Apple](https://developer.apple.com/download/all/?q=Xcode),
  needed once to extract the iOS SDK (the Mac is not needed, only the file).
- A USB cable for the device.

## Getting started

1. Download `iOSDevSetup.exe` from the releases page, or [build it](#building-from-source).
2. Run it and work down the **Setup** checklist until everything is green.
3. Plug in your device, unlock it, and tap **Trust** if it asks. The status bar shows it as connected.
4. Sign in with your Apple ID from the status bar.
5. On **Build & Run**, choose your xtool project folder (a Swift package with an `xtool.yml`; see
   [xtool's guide](https://xtool.sh/documentation/xtool/first-app)) and click **Build and run on device**.
6. First time on the device:
   - turn on **Settings > Privacy & Security > Developer Mode** (the option appears once an app
     from this PC is installed) and restart;
   - trust your Apple ID in **Settings > General > VPN & Device Management**.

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

Details, including the bridge protocol: [docs/how-it-works.md](docs/how-it-works.md).

## Limitations

- **Free Apple ID**: installed apps stop opening after 7 days (build and run again to renew), and
  Apple limits how many apps and app IDs you can register per week.
- **Keep the app open** while you use xtool from a terminal: the bridge to the device lives in it.
- No Simulator: apps run on a real device only.
- **Screen** is view only (no touch or keyboard from the PC) and needs the broadcast started on the
  device; iOS shows a red indicator while it runs. It can't show DRM-protected video.
- What xtool supports is what you can build: Swift packages (SwiftUI or UIKit), no Xcode projects.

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
- iOS Dev Setup itself sends nothing else anywhere. Its settings and `errors.log` are in
  `%LOCALAPPDATA%\iOSDevSetup`.

## Troubleshooting

| Symptom | What to do |
|---|---|
| Device bar says **Wrong driver** | A generic USB driver (e.g. from Zadig) hides the device from Apple's service. Click **Restore driver** (asks for administrator rights). |
| **Service stopped** | Click **Start service** (asks for administrator rights). |
| **Not trusted** | Unlock the device, click **Pair**, tap **Trust** on the device. |
| **In WSL** | The device is still passed through with usbipd. Click **Move to Windows**. |
| Sign-in fails with HTTP 503 | Apple sometimes refuses sign-ins from unofficial tools for a while. Wait a few minutes and try again; update xtool from Setup if it persists. |
| App installed but doesn't open | Turn on Developer Mode and trust your Apple ID on the device (see *Getting started*). The result bar says why it couldn't be opened. |
| Install stays at **Installing 86%** or **0%** | iOS won't replace an app opened from the PC, or one whose extension runs (a ScreenCast broadcast). The app closes them before installing; if you installed from a terminal, close the app or stop the broadcast on the device. |

## Building from source

Needs the .NET 10 SDK (pinned in [`global.json`](global.json)).

```powershell
dotnet publish windows/IosDevSetup/IosDevSetup.csproj -c Release -o out/publish
```

Output: `out/publish/iOSDevSetup.exe`, a single trimmed, self-contained file (.NET + Windows App SDK).
Open `IosDevSetup.slnx` in Visual Studio or Rider for development.

Notes for contributors:

- Trimming: use `x:Bind` only, source-generated JSON and regex, and keep `CsWinRTAotOptimizerEnabled`
  and `AllowUnsafeBlocks` (without them the trimmed exe crashes binding an `ObservableCollection`).
  Classes bound to XAML that implement WinRT interfaces must be `partial`.
- The WSL helpers in `windows/IosDevSetup/Scripts/` are embedded in the exe; keep them LF
  (enforced by `.gitattributes`).
- To try the sign-in dialog without an Apple account, set `IOSDEVSETUP_XTOOL` to the WSL path of a
  script that imitates xtool's prompts before starting the exe.

## Project layout

```
windows/IosDevSetup/   Windows app (WinUI 3, .NET 10)
  Pages/               Setup, Device, Build & Run, Screen, Device log, Settings
  Controls/            Status bar, output console
  Services/            Status checks, actions, WSL and process helpers, usbmux bridge and client
  Scripts/             Helpers run inside WSL (status, install, usbmux-bridge.py)
ios/ScreenCast/        Companion iOS app for the Screen page (xtool project, broadcast extension)
docs/                  How it works
```

## Contributing

Issues and pull requests are welcome. Please describe your Windows version, device model and
iOS version when reporting device problems, and leave out personal data (device names, UDIDs,
Apple IDs) from logs and screenshots.

## Credits

- [xtool](https://github.com/xtool-org/xtool) by Kabir Oberai: builds, signs and installs iOS apps on Linux.
- [libimobiledevice](https://libimobiledevice.org): talks to iOS devices from WSL.
- [pymobiledevice3](https://github.com/doronz88/pymobiledevice3) by doronz88: opens apps on the
  device (developer disk image, iOS 17 tunnel).
- [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) / WinUI 3.

## License

[MIT](LICENSE)
