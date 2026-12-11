# Device remote: see and use the device screen from the app

Status: proposed, 2026-12-11. Needs iOS 27 or later on the device; older systems keep ScreenCast.

## Why

The Screen page shows the device screen only through the ScreenCast app: it has to be installed on the device, its
broadcast started by hand on the device, and the view is read-only. To try the app being built, you still pick up
the device and touch it.

iOS 27 lets a computer stream the screen over USB and send it touches and key presses (CoreDevice display and HID
services); pymobiledevice3 11.74 drives both. With that, the app being built can be watched and used from the PC,
next to the code and its logs: click to tap, drag to swipe, type to type, with nothing installed on the device.

## Goals

- **One screen component**, used in two places:
  - the **Screen page**, full size (and its existing pop-out window);
  - a new **Device pane** in the Code view: on the right of the editor and the bottom panel, full window height,
    with its own splitter.
- Live picture of the device screen, upright, turning when the device turns.
- Left click and drag on the picture: one-finger touch. Keys typed while the picture has focus: the device's
  keyboard.
- Toolbar on the component: Home, Lock, screenshot (saved like the Screen page's today).
- The Device pane opens and closes from the View menu and a toolbar button; its width and open state are remembered.
- Streaming runs only while a component is on screen, and through one server process however many components show.
- On iOS before 27 the Screen page stays as today (ScreenCast); the Device pane says the device needs iOS 27.

## Non-goals (step 1)

- Sound, clipboard sharing, multi-finger gestures (pinch), recording video.
- Pymobiledevice3's fix for the brief "picture shrinks to a corner" during fast swipes (resolution collapse): we
  show what the device sends.
- More than one device at a time: the component shows the device the app has selected.
- A floating window for the Device pane (the Screen page can already pop out).
- Reaching the device from another computer.

## Anti-goals: failure even if it works

- Keys meant for the editor going to the device. The device gets keys only while the picture has focus, and the
  component shows it (a "keyboard" indicator, as pymobiledevice3's page does).
- Streaming (CPU, battery, device heat) while nothing shows it.
- pymobiledevice3 processes left running after the component closes or the app exits.
- Any other program on the PC, or a web page, able to drive the device through our server.
- ScreenCast users on older iOS losing what they have.

## Constraints

- pymobiledevice3 in `/opt/pymobiledevice3`, run as root, through the app's usbmux bridge
  (`USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd`) with `--userspace`, like `Scripts/device-tools.sh`.
- `developer core-device display serve-web` serves, on one HTTP origin:
  - `GET /codec`: JSON `{codec, description (base64 hvcC), display: {width, height, rotation}}`, 503 until the
    stream is up;
  - `GET /stream.bin`: endless body of messages `[u32 big-endian length][type byte][payload]`; type 0 key frame,
    1 delta frame, 2 key frame after which the decoder must be rebuilt, 3 new decoder config (JSON like `/codec`),
    4 rotation `{rotation}`, 5 `{online}`;
  - `POST /touch {type: contact|release|tap, x, y}` with x, y in 0..65535 across the panel in its native
    (portrait) orientation; `POST /button {name, state: press|down|up}`; `POST /key {usages: [...]}` (the HID
    usages held down); `POST /pli` (ask for a key frame).
  - With `--password`, every request needs HTTP Basic auth. POSTs must come from the server's own origin.
  - Several viewers at once are fine: each `/stream.bin` reader gets its own queue and starts from the last key
    frame. So the Screen page's pop-out window and the Device pane can both show the device from one server.
- The display service exists only while the developer disk image is mounted (once per device restart), like the
  other developer services `launch-app.sh` and `device-tools.sh` use.
- Frames are HEVC, decoded in the page with WebCodecs. On this PC (Intel Arc, WebView2 158) only hardware decoding
  is offered (`prefer-software` is not supported). So:
  - the component's WebView2 must run with the GPU, unlike the editor's (`EditorHost.BrowserArguments` has
    `--disable-gpu`). WebView2 requires one set of options per user data folder, so the component gets its own
    folder;
  - a PC that can't decode HEVC gets a clear message, and keeps ScreenCast on the Screen page.
- WebView2's decoder reports a 1280×720 visible area (Chromium's placeholder) unless `configure()` is given the
  size: pass `codedWidth`/`codedHeight`.
- WebCodecs needs a secure context: the page's origin is the loopback server (`http://127.0.0.1:<port>`).
- `requestAnimationFrame` stops while the WebView2 is off screen: drawing pauses by itself, decoding doesn't.
- Don't take keyboard focus away from the editor, ever, without a click on the picture.

## Approaches considered

Spike, 2026-12-10/11, iPad on iOS 27.0.1: one-shot `hid tap` and `hid button` work, at about 1.7 s per command
(a tunnel each); `serve-vnc` streams and drives the device; `serve-web` played in WebView2 at 20-23 fps with a
click on the picture landing as a tap. Streaming did not stop a running ScreenCast broadcast.

1. **pymobiledevice3's own page in the WebView2.** Least work, has everything (swipe buttons, keyboard, clipboard,
   sound). Brings its own look (a phone bezel, side trays, its branding), which doesn't fit the app and changes
   with each pymobiledevice3 release.
2. **Our own small page on pymobiledevice3's server** (chosen). Our look, inside our toolbar; depends only on the
   server's endpoints, which change less than its page. About 300 lines of JavaScript; loses the swipe-collapse
   fix (non-goal).
3. **Our own WSL helper** turning the stream into JPEG frames for today's Screen page, and taking touches on stdin.
   Works on any PC, needs no HEVC on Windows. The most code, and built on pymobiledevice3 internals. Kept as the
   fallback if HEVC turns out to be missing on many PCs.
4. **`serve-vnc` and a VNC client in the app.** Raw frames: about 10 fps reach Windows, heavy on the CPU. On Linux
   it maps clicks for a rotated picture while sending an unrotated one, so taps land wrong unless corrected.

## Design

### Where it lives

- Code view: the `Body` grid in `MainWindow.xaml` gets two columns after `Main`: a splitter and the Device pane.
  The pane spans the editor and the bottom panel. Default width 480, minimum 280; the explorer keeps its column.
- View menu: "Device" (toggle), next to the other panel toggles; a toolbar button with the same effect. Settings
  keep `DeviceVisible` and `DeviceWidth`, like `DockVisible`/`DockHeight`.
- Screen page: when the selected device runs iOS 27 or later (`EnvStatus.DeviceOs`) and HEVC decoding works, the
  page shows only the component: Connect, Install ScreenCast and the ScreenCast image are hidden (my call: the new
  view does everything ScreenCast does, without steps on the device). Older devices, or a PC that can't decode
  HEVC, get today's ScreenCast page unchanged. The page text follows ("Live view and control of the device over
  the USB cable").

### The component (`Controls/DeviceScreenView`)

- A toolbar row (Home, Lock, screenshot, a "keyboard" indicator, a status text) and the WebView2 below it.
- Status shown over the picture area when there is no picture: "Starting…", "Device needs iOS 27 or later",
  "No device", "This PC can't decode the stream (HEVC)", or the server's error.
- Screenshot: the page draws the last frame, upright, into a PNG, which the component saves the way the Screen
  page saves its JPEG today.
- Home and Lock: `POST /button`, sent by the page on a web message from the toolbar.
- On screen means loaded, in the window, and neither it nor a parent collapsed. Coming on screen: acquire the
  server and load the page; going off screen: release the server and leave the page (navigate to `about:blank`),
  so the decoder stops.

### The page (`Screen/screen.html`, `screen.js`, `screen.css`)

Embedded like `Editor\*.*`. Served by the component through `WebResourceRequested` at
`http://127.0.0.1:<port>/app/…`, so the page has the server's origin: `fetch` and `POST` are same-origin, the
origin check passes, and loopback is a secure context. Pymobiledevice3's own pages under that origin are never
navigated to.

- Video: `GET /codec`, then `VideoDecoder.configure({codec, description, codedWidth: display.width,
  codedHeight: display.height, hardwareAcceleration: 'prefer-hardware'})`; read `/stream.bin` with a stream reader;
  types 0/1 decode, 2 rebuilds the decoder then decodes, 3 reconfigures, 4 turns the picture, 5 shows "device
  offline". On decoder error: rebuild, ask `/pli`, wait for a key frame. Keep only the latest frame, draw it in
  `requestAnimationFrame` on a canvas, turned upright by the rotation and fitted to the area (letterboxed).
- Touch: pointer down, move and up on the canvas become `/touch` contact, contact, release, with the point mapped
  back from the upright picture to the panel's native orientation (rotation `-90`: screen (sx, sy) → native
  (1 − sy, sx)). Pointer capture keeps a drag going outside the canvas. Moves are sent no faster than frames
  arrive.
- Keys: while the canvas has focus, `keydown`/`keyup` keep the set of held HID usages (letters, digits, symbols,
  Enter, Backspace, Tab, Escape, arrows, modifiers) and `POST /key` the set on each change.
  - By physical key (`event.code`), as pymobiledevice3's page does: the device's hardware keyboard layout must
    match the PC's (for example French AZERTY on both); the component's help text says so.
  - Ctrl is sent as ⌘ Command and Alt as ⌥ Option (decided with the user), so Ctrl+C/V/X/Z/A copy, paste, undo
    and select on the device as they do on Windows. AltGr (Windows sends it as Ctrl plus right Alt) is sent as
    Option alone. Characters typed with AltGr on Windows land where the device's layout puts Option+key, which
    can differ (a known limit of step 1). A key combination bound
  to an app command in the app's keybindings (Ctrl+B build, F5 run, …) still runs that command; every other key
  goes to the device, Escape included. Keys stop going to the device when focus leaves the picture (a click
  elsewhere in the app); on leaving, the page releases every held key (`/key` with an empty set).
- Talks to the component by web messages: `ready`, `state` (starting, playing, offline, error with text,
  unsupported), `keyboard` (on/off), `screenshot` (PNG base64); and receives `button`, `screenshot`.

### The server (`Services/Screen/ScreenServer`)

- One instance for the app. `Acquire()` by each component coming on screen, `Release()` going off; the server
  starts on the first acquire and stops 15 s after the last release (switching tabs doesn't restart it).
- Start: a free loopback port (chosen on Windows, retried if WSL refuses it) and a random password per run; runs
  `Scripts/screen-serve.sh PORT PASSWORD [UDID]` through `Wsl.RunAsync` as root. The script first mounts the
  developer disk image if needed (`mounter auto-mount`, as `device-tools.sh` does; it prints a marker line while
  mounting so the component can say "Preparing the device…"), then `exec`s
  `pymobiledevice3 developer core-device display serve-web --bind 127.0.0.1 --http-port PORT --password PASSWORD
  --no-audio --userspace [--udid UDID]`, so cancelling the run ends pymobiledevice3 itself.
- Ready when `GET /codec` answers 200: polled up to 30 s after serve-web starts, the mount allowed up to 300 s
  before that, like `launch-app.sh`. Its log lines go to an Output channel ("Screen").
- Run (build, install, launch) while the picture plays: the stream keeps going (my call). The stream is small
  (HEVC, a few Mbit/s) but shares the usbmux bridge with the install; the manual test compares install time with
  and without the picture. If installs stall or take clearly longer, the server pauses during install and launch
  (the component shows "Paused while installing") and resumes after.
- The page gets the password through the component (web message or URL fragment, never a query string or the
  log) and sends it as Basic auth on every request; the component's intercepted responses don't need it.
- Restarts when the selected device changes; stops when the device goes away; stops on app exit.

### Accessibility

Toolbar buttons have names and tooltips; the picture has a name ("Device screen, click to use it"); the keyboard
indicator is text, not only color; status text is announced as it changes.

## Testing

- Unit (IosDevSetup.Tests, no device): the script line runs `exec` and passes `--bind 127.0.0.1` and
  `--password`; the iOS-version gate ("26.4" no, "27.0.1" yes, empty no); server reference counting and the 15 s
  stop (fake clock); port and password never written to the Output channel.
- Page logic that can run in Node without a browser (message parser for `/stream.bin`, rotation and touch
  mapping, key-to-usage table) gets small JavaScript tests if the project has a runner for them; otherwise the
  mapping lives in C# tests by mirroring the formula.
- On the device (manual, with a small test app: a counter, an "Add one" button, a line logged every 2 s with the
  counter, and a text field): picture appears in both places, and in both at once (pop-out window and pane); a
  click counts (the logged counter skips a number); drag scrolls; typing goes into the text field; Home; turning
  the device turns the picture and taps still land; first start after a device restart (mount); Run while the
  picture plays (install time compared); hiding the pane stops the stream (no pymobiledevice3 left after 15 s); a
  ScreenCast broadcast already running on the device doesn't disturb it; iOS before 27 and no-HEVC messages.

## Left to the builder

- Port choice and retry details; the poll interval for readiness.
- Exact toolbar icons and status wording.
- Whether moves are coalesced per animation frame or per arriving frame.
- The key table beyond the keys listed above.
- How the Screen page decides "HEVC works" (ask the component once and remember it for the session is fine).

## Step 2, for later

Sound, clipboard, pinch, the swipe-collapse fix, a floating Device window, a picture-in-picture while debugging.
