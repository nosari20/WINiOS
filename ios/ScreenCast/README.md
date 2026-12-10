# ScreenCast

A small iOS app that shows the device screen on your PC, in the **Screen** page of iOS Dev Setup,
over the USB cable. View only: no touch or keyboard input.

It contains a ReplayKit *broadcast upload extension*. While you broadcast, iOS hands the extension
every frame of the screen; the extension scales it down, encodes it as JPEG and serves it on a
port that only the USB link can reach.

## Install

From iOS Dev Setup: **Screen > Install ScreenCast**. It builds this folder with xtool, closes a
running ScreenCast and its broadcast first (iOS won't update an app while it broadcasts), installs
it, opens it on the device and starts waiting for the broadcast. Or from WSL (stop any broadcast
first):

```sh
cd ios/ScreenCast
xtool dev run -c release --usb
```

With a free Apple ID this registers two app IDs (the app and its extension), and the app stops
opening after 7 days like any other app you install; install it again to renew.

## Use

1. Connect the device to the PC with the cable.
2. In iOS Dev Setup, open **Screen** and click **Connect**.
3. On the device, open ScreenCast, tap the round button, then **Start Broadcast**.

To stop, tap the red indicator at the top of the screen, or the Screen Recording control in
Control Center (you can also start from there: long-press it and choose ScreenCast).

## Stream format

The extension listens on TCP port **52525**, on the device's loopback interface only. Apple Mobile
Device Service on the PC forwards a connection to it through the cable (usbmux *Connect*, like
`iproxy`), so nothing on the Wi-Fi network can see the screen.

On connect the extension sends the 4 bytes `SCF1`, then frames: a 4-byte big-endian length and
that many bytes of JPEG. At most 30 frames per second, longest side 1280 pixels, quality 0.6
(see `StreamProtocol` in `Sources/ScreenCastBroadcast/FrameServer.swift`). A client that hasn't
finished reading a frame skips the next ones, so a slow link drops frames instead of lagging.

One client at a time: while one is connected, a new connection receives `BUSY` and is closed.
Other apps on the device can reach a loopback port too, so this is what keeps one from reading the
screen unnoticed: if it connects first, the Screen page is refused and warns you. It is not
authentication: only start the broadcast on a device whose apps you trust.

Any client can read it, for example with libimobiledevice's `iproxy 52525 52525` and a few lines of
Python.

## Layout

```
Package.swift                 Two library products: ScreenCast (app), ScreenCastBroadcast (extension)
xtool.yml                     Bundle ID, Info.plists, extension list
Config/App-Info.plist         App Info.plist keys
Config/Broadcast-Info.plist   Extension point and principal class (SampleHandler)
Sources/ScreenCast/           SwiftUI app with the broadcast picker
Sources/ScreenCastBroadcast/  SampleHandler (frames in), FrameEncoder (JPEG), FrameServer (frames out)
```

## Notes

- **`-ObjC` linker flag.** iOS creates `SampleHandler` from its name in the Info.plist, so no code
  refers to it. xtool links each extension from a static archive, and without `-ObjC` the linker
  leaves the extension empty; signing then fails with *"Can't find free space of LoadCommands for
  CodeSignature"*. Other xtool extensions with a principal class need the same flag.
- **Memory.** Broadcast extensions are limited to about 50 MB. The encoder reuses one `CIContext`
  without caching and only encodes when a PC is connected and ready.
- **Bundle ID.** Change `bundleID` in `xtool.yml` to your own if you like; the app finds its
  extension at run time, so nothing else needs to change.
