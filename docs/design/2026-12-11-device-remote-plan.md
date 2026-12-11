# Device remote Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** See and use the device screen (iOS 27+) from the app, on the Screen page and in a new Device pane in the Code view: click to tap, type to type, Home, Lock, screenshot.

**Architecture:** A `device-tools.sh screen` subcommand runs pymobiledevice3's `serve-web` (loopback, random password). One shared `ScreenServer` starts it while any view is on screen (reference counted, 15 s linger). A `DeviceScreenView` control hosts a GPU-enabled WebView2 showing our own page (`Screen/screen.*`), served from embedded resources at the server's origin. The page decodes the HEVC stream with WebCodecs and posts touches and keys to the server. Pure logic is unit tested in C# (`Services/Screen/`) and in Node (`screen-core.js`).

**Tech Stack:** .NET 10, WinUI 3 (WindowsAppSDK 2.7.2), WebView2, WebCodecs, xUnit, Node 25 `node --test` (already on the dev machine), pymobiledevice3 11.74.0 in WSL.

**Spec:** `docs/design/2026-12-11-device-remote.md`

All paths below are relative to `windows/` unless they start with `docs/`. C# tests run with
`cd windows/IosDevSetup.Tests && dotnet test --filter "FullyQualifiedName~<Class>"`; page tests with
`node --test windows/IosDevSetup.Tests/Js/`; the app builds with `cd windows/IosDevSetup && dotnet build -c Debug -v q -nologo`.

## Global Constraints

- iOS 27 or later (`EnvStatus.DeviceOs` major ≥ 27). Older devices keep today's ScreenCast Screen page, unchanged.
- Server: `serve-web --bind 127.0.0.1 --password <random> --no-audio --userspace`, started by `exec`, so cancelling the WSL run ends pymobiledevice3. Linger 15 s after the last view hides. Readiness: `GET /codec` 200 within 30 s of serve-web starting; mount allowed 300 s before that.
- The password: 24 characters `[A-Za-z0-9]`, new each run. It reaches the page only in the `init` web message, never in a URL or the Output channel.
- The component's WebView2 has its own user data folder `Path.Combine(AppSettings.DataDir, "screen-webview")`, and no `--disable-gpu`.
- Lockdown, as the editor's: navigation only to `http://127.0.0.1:<port>/app/screen.html` or `about:blank`; new windows, downloads and permission requests refused; accelerator keys, context menus, script dialogs, status bar, autofill, zoom control, swipe navigation and host objects off; DevTools only in Debug builds; web messages accepted only from origin `http://127.0.0.1:<port>`.
- Keys by physical key (`event.code`). Ctrl is sent as Command (0xE3 left, 0xE7 right), Alt as Option (0xE2 left, 0xE6 right). AltGr (Windows: ControlLeft + AltRight) is sent as Option alone. Chords bound in the app's keybindings run the app command instead.
- Touch: 0..65535 across the panel in its native orientation; the page maps the upright picture back (rotation −90: screen (sx, sy) → native (1 − sy, sx)).
- Testing never installs anything on the device except through the app's normal Run. The device test app is a throwaway: a counter with an "Add one" button, a line logged every 2 s, and a text field.
- No personal data in commits or screenshots (screenshot mode for any image). WSL scripts stay LF. Commits end with the session's `Co-Authored-By` and `Claude-Session` trailers.

## Review Focus

1. **The device turns while the picture shows** (portrait ↔ landscape, both landscape sides). Expected: the picture turns, and taps land where clicked. Tests: Task 4 `toNative` for rotations 0, 90, −90 and 180, plus the device check in Task 9.
2. **A stream message split across network reads** (a header across two chunks, many messages in one chunk). Expected: every frame decodes. Test: Task 4 `parser handles messages split anywhere`.
3. **French AZERTY with AltGr, and focus leaving while a key is held.** Expected: AltGr+key sends Option+key, never Command+Option. Leaving the picture releases every key (no stuck Command on the device). Tests: Task 4 `altgr is option alone` and `clear releases everything`.
4. **The pane hidden, the Screen page left, or the app closed while streaming.** Expected: no pymobiledevice3 process left 15 s later, and none at once on exit. Tests: Task 2 lease tests, plus the process check in Task 9.
5. **The Output channel, or a log, showing the password** (serve-web prints it, or a failed command echoes it). Expected: never shown. Test: Task 1 `Clean_line_hides_the_password`.

---

### Task 1: The server command and its pure helpers

**Files:**
- Modify: `IosDevSetup/Scripts/device-tools.sh` (new `screen` case, usage line, header comment)
- Create: `IosDevSetup/Services/Screen/ScreenSupport.cs`
- Modify: `IosDevSetup.Tests/IosDevSetup.Tests.csproj` (Compile `..\IosDevSetup\Services\Screen\**\*.cs`, Exclude `..\IosDevSetup\Services\Screen\ScreenServer.cs`, Link `App\Screen\...`)
- Test: `IosDevSetup.Tests/ScriptTests.cs`, `IosDevSetup.Tests/ScreenSupportTests.cs`

**Interfaces:**
- Produces: `device-tools.sh screen <port> <password> [udid]`, and in `IosDevSetup.Services.Screen`:
  `public static class ScreenSupport` with `bool IosSupports(string? deviceOs)`, `string NewPassword()`,
  `string Command(string scriptPath, int port, string password, string? udid)`, `string AuthHeader(string password)`,
  `string? CleanLine(string line, string password)`, `bool IsPreparing(string line)`, `int FreeLoopbackPort()`.

- [ ] **Step 1: Write the failing tests:**

```csharp
// ScriptTests
[Fact] public void Screen_command_mounts_then_execs_serve_web()
// the "screen)" case calls mount_image before a line matching
// ^\s*exec "\$P" developer core-device display serve-web .*--bind 127\.0\.0\.1 .*--password "\$3" .*--no-audio .*--userspace
// and passes --udid "$4" only when $4 is set
// ScreenSupportTests
[Fact] public void Ios_27_and_later_are_supported()   // "27.0.1","27","28.1" true; "26.4","",null,"abc" false
[Fact] public void Passwords_are_random_and_plain()   // 24 chars, all [A-Za-z0-9], two calls differ
[Fact] public void Command_execs_the_script_quoted()  // Command("/mnt/c/x y/device-tools.sh", 8765, "pw", null) == "exec bash '/mnt/c/x y/device-tools.sh' screen 8765 'pw'"; with udid "00-1" ends " '00-1'"
[Fact] public void Auth_header_is_basic()             // AuthHeader("pw") == "Basic " + Convert.ToBase64String("screen:pw"u8)
[Fact] public void Clean_line_hides_the_password()    // "2026-12-11 06:51:45 HOST pymobiledevice3.remote.core_device.screen_stream[601862] INFO Open http://127.0.0.1:8765/ pw=abc" with password "abc" -> "Open http://127.0.0.1:8765/ pw=•••"; "   " -> null
[Fact] public void Mount_line_means_preparing()       // IsPreparing("Mounting the developer disk image (once per device restart)...") true; "Open http://..." false
[Fact] public void Free_port_is_usable()              // FreeLoopbackPort() in 1024..65535, and a TcpListener can bind it
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.** The script case: `screen) [ -n "$2" ] && [ -n "$3" ] || usage; mount_image || exit 1; exec "$P" developer core-device display serve-web --bind 127.0.0.1 --http-port "$2" --password "$3" --no-audio --userspace ${4:+--udid "$4"}`. `ScreenSupport.Command` quotes with the same rule as `Wsl.Quote` (a private copy, since `Wsl` isn't linked into the tests). `CleanLine` strips the same prefix as the script's `tidy()` regex.
- [ ] **Step 4: Run to verify they pass, then the whole suite.**
- [ ] **Step 5: Commit**: `git commit -m "Add the screen server command"`.

### Task 2: Reference counting with a linger

**Files:**
- Create: `IosDevSetup/Services/Screen/ScreenLease.cs`
- Test: `IosDevSetup.Tests/ScreenLeaseTests.cs`

**Interfaces:**
- Produces: `public sealed class ScreenLease(Func<CancellationToken, Task> run, TimeSpan linger, Func<TimeSpan, CancellationToken, Task>? delay = null)` with `IDisposable Acquire()` (disposing twice releases once), `void Restart()`, `int Holders`, `bool Running`. Thread-safe (one lock).

- [ ] **Step 1: Write the failing tests** (the `delay` seam returns a `TaskCompletionSource` task the test completes):

```csharp
[Fact] public void First_acquire_starts_second_does_not()        // two Acquire() -> run called once
[Fact] public void Last_release_stops_after_the_linger()          // release both; run's token not cancelled until the delay completes, then cancelled
[Fact] public void Acquire_during_the_linger_keeps_it_running()   // release, Acquire before delay completes, complete delay -> token not cancelled
[Fact] public void Restart_runs_again_only_when_held()            // held: Restart -> old token cancelled, run called again; not held: nothing
[Fact] public void A_run_that_ends_by_itself_starts_on_next_acquire() // run task completes -> Running false; next Acquire calls run again
[Fact] public void Disposing_twice_releases_once()
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.** The default `delay` is `Task.Delay`.
- [ ] **Step 4: Run to verify they pass.**
- [ ] **Step 5: Commit**: `git commit -m "Share the screen server between views"`.

### Task 3: Messages between the app and the screen page, and the page's files

**Files:**
- Modify: `IosDevSetup/Services/Parsing/KeyChord.cs` (`Keybindings.ForScreen()`, default `("Ctrl+Shift+D", "toggle-device")`)
- Create: `IosDevSetup/Services/Screen/ScreenProtocol.cs`, `IosDevSetup/Services/Screen/ScreenAssets.cs`
- Test: `IosDevSetup.Tests/ScreenProtocolTests.cs`, `IosDevSetup.Tests/ScreenAssetsTests.cs`, `IosDevSetup.Tests/EditorKeysTests.cs`

**Interfaces:**
- Consumes: `DomChord(int KeyCode, bool Ctrl, bool Shift, bool Alt)`, `Keybindings.Bindings`.
- Produces:
  - `public IReadOnlyList<(DomChord Chord, string Command)> Keybindings.ForScreen()`: every binding, `save` included (unlike `ForEditor`).
  - `ScreenProtocol`, host to page, each a JSON string: `Init(string password, string theme, IReadOnlyList<(DomChord Chord, string Command)> keys)` (theme `"light"`/`"dark"`), `Button(string name)` (`"home"`, `"lock"`), `Screenshot()`.
  - Page to host: `public abstract record ScreenEvent` with `Ready`, `StateChanged(string Kind, string? Text)` (kinds `starting`, `playing`, `offline`, `error`, `unsupported`), `KeyboardChanged(bool On)`, `Shot(byte[] Png)`, `Key(string Command)`, parsed by `public static ScreenEvent? Parse(string json)`. The wire format is `{"type":"<camelCase>", ...}`, written with `Utf8JsonWriter`.
  - `ScreenAssets`: `public static (string Resource, string ContentType)? Resolve(Uri uri, int port)` and `public static Stream? Open(string resource)` (embedded resources).

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Screen_table_has_app_commands_and_save()  // ForScreen() of Create(null): Ctrl+B "build", F5 "run", Ctrl+S "save", Ctrl+Shift+D "toggle-device"; no Ctrl+C
[Fact] public void Init_carries_password_theme_and_keys()    // Init("pw","dark",[(new DomChord(66,true,false,false),"build")]) -> password "pw", theme "dark", keys[0] {keyCode 66, ctrl true, command "build"}
[Fact] public void Page_messages_parse()                     // ready; {"type":"state","kind":"error","text":"x"}; {"type":"keyboard","on":true}; {"type":"key","command":"build"}; {"type":"shot","png":"iVBORw0KGgo="} -> Shot with those bytes
[Fact] public void Bad_messages_are_ignored()                // "", "[]", "{}", {"type":"state","kind":"nope"}, {"type":"shot","png":"%%"}, a shot over 32 MB -> null
[Fact] public void Assets_resolve_only_the_page_files()      // http://127.0.0.1:8765/app/screen.html -> ("screen/screen.html","text/html; charset=utf-8"); .js -> text/javascript; .css -> text/css
                                                              // null for: other port, https, /app/../x, /codec, /app/unknown.js, http://localhost:8765/app/screen.html
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.** Add the toggle-device default, a palette entry `new("toggle-device", "View: Show or hide the device", "")` and its `Execute` case comes in Task 7. `ScreenAssets.Open` reads `Assembly.GetManifestResourceStream`.
- [ ] **Step 4: Run to verify they pass, then the whole suite.**
- [ ] **Step 5: Commit**: `git commit -m "Define the messages between the app and the screen page"`.

### Task 4: The page's pure core

**Files:**
- Create: `IosDevSetup/Screen/screen-core.js`
- Create: `IosDevSetup.Tests/Js/screen-core.test.js`

**Interfaces:**
- Produces, on `globalThis.ScreenCore` in the browser and `module.exports` in Node:
  - `createFrameParser(onMessage)` returning `{ push(Uint8Array) }`; `onMessage({type, payload: Uint8Array})`; throws on a length over 16 MiB.
  - `decoderConfig(codecJson)` → `{codec, description: Uint8Array, codedWidth, codedHeight, hardwareAcceleration: 'prefer-hardware'}` (size from `display`).
  - `contentRect(frame, display)` → `{x: 0, y: 0, width: min(display.width, frame.codedWidth), height: min(display.height, frame.codedHeight)}`.
  - `uprightSize(width, height, rotation)` → `{width, height}`, swapped for ±90.
  - `toNative(fx, fy, rotation)` → `{x, y}` integers 0..65535 (fx, fy are 0..1 across the upright picture; rotation is degrees clockwise that turn the frame upright).
  - `createKeys()` → `{ down(code), up(code), clear() }`, each returning the new usage array to send, or `null` when nothing changed.

- [ ] **Step 1: Write the failing tests** (`node:test`, `node:assert/strict`):

```js
test('parser handles messages split anywhere')  // 3 messages (types 0, 4, 5) fed whole, byte by byte, and in chunks of 7 -> same 3 {type, payload}
test('parser rejects absurd lengths')           // header 0x7fffffff -> throws
test('decoderConfig takes the display size')    // {codec:'hev1.1.6.L150.B0', description:'AAEC', display:{width:1640,height:2360,rotation:-90}} -> codedWidth 1640, codedHeight 2360, description [0,1,2]
test('contentRect undoes the 1280x720 placeholder') // frame {codedWidth:1648, codedHeight:2384} with display 1640x2360 -> {0,0,1640,2360}
test('uprightSize swaps for quarter turns')     // (1640,2360,-90) -> {2360,1640}; (1640,2360,90) -> {2360,1640}; (1640,2360,180) -> {1640,2360}
test('toNative follows the rotation')           // r=-90: (0.501,0.566) -> {x:28442, y:32833}; r=0: (0.25,0.5) -> {16384,32768}; r=90: (0.25,0.5) -> {32768,49151}; r=180: (0.25,0.5) -> {49151,32768}; clamps (1.2,-0.1)
test('ctrl is command and alt is option')       // down ControlLeft -> [0xE3]; down KeyC -> [0xE3,0x06]; up both -> []; AltLeft -> [0xE2]; ControlRight -> [0xE7]
test('altgr is option alone')                   // down ControlLeft, down AltRight -> [0xE6]; down Digit0 -> [0xE6,0x27]
test('clear releases everything')               // after down ShiftLeft + KeyA, clear() -> []; clear() again -> null
test('unknown keys change nothing')             // down 'MetaLeft' / 'Fn' -> null
```

- [ ] **Step 2: Run** `node --test windows/IosDevSetup.Tests/Js/` **to verify they fail.**
- [ ] **Step 3: Implement.** The key table: KeyA–KeyZ 0x04–0x1D, Digit1–Digit9 0x1E–0x26, Digit0 0x27, Enter 0x28, Escape 0x29, Backspace 0x2A, Tab 0x2B, Space 0x2C, Minus 0x2D, Equal 0x2E, BracketLeft 0x2F, BracketRight 0x30, Backslash 0x31, Semicolon 0x33, Quote 0x34, Backquote 0x35, Comma 0x36, Period 0x37, Slash 0x38, CapsLock 0x39, F1–F12 0x3A–0x45, Home 0x4A, PageUp 0x4B, Delete 0x4C, End 0x4D, PageDown 0x4E, ArrowRight 0x4F, ArrowLeft 0x50, ArrowDown 0x51, ArrowUp 0x52, IntlBackslash 0x64; ShiftLeft 0xE1, ShiftRight 0xE5, plus the Global Constraints' modifiers. While AltRight is held, 0xE3 is left out. Usages are listed in press order.
- [ ] **Step 4: Run to verify they pass.**
- [ ] **Step 5: Commit**: `git commit -m "Screen page core: stream messages, rotation, keys"`.

### Task 5: The screen page

**Files:**
- Create: `IosDevSetup/Screen/screen.html`, `IosDevSetup/Screen/screen.js`, `IosDevSetup/Screen/screen.css`
- Modify: `IosDevSetup/IosDevSetup.csproj` (`EmbeddedResource Include="Screen\*.*" LogicalName="screen/%(Filename)%(Extension)"`)

**Interfaces:**
- Consumes: `ScreenCore` (Task 4); the messages of Task 3 (the page implements their other half); serve-web's `/codec`, `/stream.bin`, `/touch`, `/key`, `/button`, `/pli` (spec, Constraints).

- [ ] **Step 1: Write the page.**
  - `screen.html`: CSP `default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data: blob:`. One focusable canvas (`tabindex=0`, `aria-label="Device screen, click to use it"`), a status line, and it loads `screen-core.js` then `screen.js`.
  - `screen.js` waits for `init` before any request, and sends `Authorization: <Basic header built like ScreenSupport.AuthHeader>` on every fetch. Starting: `state starting`, then `GET /codec` retried every second (503 or network error). If `VideoDecoder.isConfigSupported` of the config is false: `state unsupported`. Video and touch follow the spec's "The page". `toNative` takes the click's position across the canvas's drawn box, not the element box. Moves are coalesced to one `/touch` per animation frame. A failed key-frame decode leads to `/pli`, then waits for type 0 or 2.
  - Keys: `keydown`/`keyup` on the canvas. A chord in `init.keys` (matched by `keyCode` and modifiers, as `editor.js` does) gets `preventDefault` and posts `key`. Otherwise `preventDefault` and `POST /key` with what `createKeys` returns. `blur` and `visibilitychange` call `clear()`. `focus`/`blur` post `keyboard`.
  - `screenshot` draws the last frame, upright, cut to `contentRect`, into an `OffscreenCanvas`, and posts `shot` with the base64 PNG.
  - `screen.css`: black background, canvas centered and letterboxed; status text in the system font, light on dark.
- [ ] **Step 2: Build** (`dotnet build`). Expected: 0 errors, and the four `screen/*` resources in the assembly (`ScreenAssetsTests` from Task 3 now resolve real streams: add `Assert.NotNull(ScreenAssets.Open("screen/screen.html"))`, and run it).
- [ ] **Step 3: Commit**: `git commit -m "Add the screen page"`.

### Task 6: The shared server and the screen control

**Files:**
- Create: `IosDevSetup/Services/Screen/ScreenServer.cs`, `IosDevSetup/Controls/DeviceScreenView.xaml`, `IosDevSetup/Controls/DeviceScreenView.xaml.cs`

**Interfaces:**
- Consumes: `ScreenSupport`, `ScreenLease`, `ScreenProtocol`, `ScreenAssets`, `Keybindings.ForScreen()`, `Wsl.RunAsync`, `Scripts.ExtractForWsl(Scripts.DeviceTools)`, `Output.To(Output.Screen)`, `AppState.Current.Status` / `StatusChanged`.
- Produces:
  - `public sealed record ScreenServerState(ScreenServerKind Kind, int Port, string Password, string? Message)` with `enum ScreenServerKind { Stopped, Preparing, Starting, Ready, Failed }`.
  - `public sealed class ScreenServer` with `static ScreenServer Shared`, `ScreenServerState State`, `event Action<ScreenServerState>? Changed` (any thread), `IDisposable Acquire()`, `void StopNow()` (app exit).
  - `public sealed partial class DeviceScreenView : UserControl` with `bool Active { get; set; }`, `static bool? HevcSupported { get; }`, `event Action? HevcUnsupported`, `Func<string, bool>? RunCommand` (the host runs `key` commands; true when handled).

- [ ] **Step 1: Write `ScreenServer`.** The run: a free port, a new password, `Preparing` on an `IsPreparing` line, `Starting` once serve-web prints, `Ready` when `GET http://127.0.0.1:<port>/codec` with the auth header answers 200 (polled every 500 ms, 30 s after the last mount line), `Failed` with the last cleaned line when the run ends while held. When the run ends before `Ready` with a line containing `address already in use`, it retries once on a new port. Lines go through `CleanLine` to the Screen channel. `AppState.StatusChanged`: a changed `DeviceUdid` calls the lease's `Restart()`, and no device calls it too (the run fails fast and shows "No device"). The app's exit calls `StopNow()`.
- [ ] **Step 2: Write `DeviceScreenView`.**
  - XAML: a toolbar row (Home `&#xE80F;`, Lock `&#xE72E;`, Screenshot `&#xE722;`, the status text) and a Grid with the `WebView2` and a status overlay (text, ProgressRing). The toolbar also has a "Keyboard" text badge, shown while keys go to the device, with the tooltip "Keys go to the device. Its hardware keyboard layout must match this PC's." The status text has `AutomationProperties.LiveSetting="Polite"`.
  - Overlay texts, exactly: "No device", "Device needs iOS 27 or later", "Preparing the device…", "Starting…", "This PC can't decode the stream (HEVC)", "Device offline", or the server's error. Toolbar buttons have `IsTabStop` true, names and tooltips, and never take focus from the picture on click (`AllowFocusOnInteraction="False"`).
  - Code: the environment and lockdown per Global Constraints. `AddWebResourceRequestedFilter("http://127.0.0.1:<port>/app/*")`, re-added when the port changes, answering from `ScreenAssets` (404 otherwise). `Active = true`: check the device (`IosSupports`, `DeviceReady`) or show the overlay text, acquire, wait for `Ready`, navigate to the page, send `Init` on `ready`. `Active = false`: navigate to `about:blank` and dispose the lease. `Unloaded` sets `Active = false`. `unsupported` sets `HevcSupported = false` and raises `HevcUnsupported`. `shot` opens a `FileSavePicker` (PNG, suggested name `screen-<yyyyMMdd-HHmmss>`) like `ScreenPage.Save_Click`. `key` calls `RunCommand`.
- [ ] **Step 3: Build.** Expected: 0 errors, 0 new warnings.
- [ ] **Step 4: Commit**: `git commit -m "Add the shared screen server and the screen control"`.

### Task 7: The Device pane in the Code view

**Files:**
- Modify: `IosDevSetup/MainWindow.xaml`, `IosDevSetup/MainWindow.xaml.cs`, `IosDevSetup/Services/AppSettings.cs`
- Test: `IosDevSetup.Tests/AppSettingsTests.cs`, `IosDevSetup.Tests/MenuTests.cs`

**Interfaces:**
- Consumes: `DeviceScreenView` (Task 6), `toggle-device` (Task 3).
- Produces: `AppSettings.DeviceVisible` (default `false`), `AppSettings.DeviceWidth` (default `480`).

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Device_pane_is_closed_and_480_wide_by_default()  // new AppSettings(): DeviceVisible false, DeviceWidth 480; both round-trip through Save/Load
[Fact] public void View_menu_toggles_the_device()                   // View menu has a ToggleMenuFlyoutItem Tag "toggle-device", Text "Device"
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.** In `Body`: columns `DeviceSplitterColumn` (Auto) and `DeviceColumn` after `Main`, holding a `Splitter x:Name="DeviceSplitter"` (`AutomationProperties.Name="Device width"`) and a `controls:DeviceScreenView x:Name="DevicePane"` with a left divider border. `ApplyDevice()` mirrors `ApplyExplorer`: shown when `Settings.DeviceVisible && _view == "code"`, width clamped to `280..Body.ActualWidth / 2`. It sets `DevicePane.Active` and `DeviceMenuItem.IsChecked`. The splitter drag (mirror of `ExplorerSplitter`, inverted delta) saves `DeviceWidth`. `ToggleDevice()` mirrors `ToggleDock`. Command `toggle-device` goes in `Execute`. A toolbar `ToggleButton x:Name="DeviceToggle"` (glyph `&#xE8EA;`, tooltip "Device screen (Ctrl+Shift+D)") goes left of the account menu, hidden by `FitToolbar` under 900 px. `DevicePane.RunCommand = c => { _ = RunCommandAsync(c); return true; }`. In the window's `Closed` handler, next to `MonitorPanel.Stop()`, call `ScreenServer.Shared.StopNow()`.
- [ ] **Step 4: Run the tests, the whole suite, and build.**
- [ ] **Step 5: Quick look** in a test copy of the app (separate data folder): Ctrl+Shift+D in the Code view shows the pane, and the picture appears within the readiness time. Hiding it leaves no `serve-web` process 15 s later. A full check comes in Task 9.
- [ ] **Step 6: Commit**: `git commit -m "Show the device next to the code"`.

### Task 8: The Screen page uses the control on iOS 27

**Files:**
- Modify: `IosDevSetup/Pages/ScreenPage.xaml`, `IosDevSetup/Pages/ScreenPage.xaml.cs`, `IosDevSetup/MainWindow.xaml.cs` (`Navigate`, `PopOutScreen`)

**Interfaces:**
- Consumes: `DeviceScreenView`, `ScreenSupport.IosSupports`, `DeviceScreenView.HevcSupported`.
- Produces: `public void ScreenPage.SetShown(bool shown)`.

- [ ] **Step 1: Implement.** The page holds a `controls:DeviceScreenView x:Name="Remote"` in row 3, over the ScreenCast border. `UpdateMode()` (on load, `AppState.StatusChanged` and `HevcUnsupported`): when `IosSupports(DeviceOs) && HevcSupported != false`, hide Connect, Install ScreenCast, the hint, the stats and the ScreenCast border; show `Remote`; set the description to "Live view and control of the device over the USB cable. Click to tap, drag to swipe, type to type." Otherwise it is today's page, and `Remote.Active = false`. `SetShown(shown)` sets `Remote.Active = shown && remote mode`. MainWindow calls `_screen.SetShown(true)` when the Screen view or its pop-out window shows it, and `false` when it leaves or the window closes.
- [ ] **Step 2: Build; run the whole suite.**
- [ ] **Step 3: Commit**: `git commit -m "Screen page: live control on iOS 27"`.

### Task 9: On the device, docs

**Files:**
- Modify: `docs/how-it-works.md`, `README.md` (feature list), `docs/design/2026-12-11-device-remote.md` (Status: built)

- [ ] **Step 1: Device check.** Use a test copy of the app (separate data folder, `IOSDEVSETUP_NO_BRIDGE=1` when the main app runs) and the throwaway test app. Every item of the spec's Testing "On the device" list:
  - Taps are checked by the logged counter skipping a number.
  - Process checks run `pgrep -fa "[s]erve-web"` in WSL.
  - Run while the picture plays: install time against Run with the pane closed; three runs each.
  - Record the results in the ledger.
- [ ] **Step 2: Only if Run's install stalls, or takes over 25 % longer with the picture.** `ScreenServer` gets `void Pause(bool paused)`, called by the build service around install and launch: paused cancels the run, unpaused starts it again if held. The control shows "Paused while installing". Test in `ScreenLeaseTests`: `Paused_lease_stops_and_resumes_when_held`.
- [ ] **Step 3: Docs.**
  - `how-it-works.md`: a "Device screen" section covering the server, the page and the iOS 27 requirement, and the keyboard layout note (the device's hardware keyboard layout must match the PC's).
  - README: one feature line.
  - No new screenshot. Existing screenshots don't show the pane, which is closed by default.
- [ ] **Step 4: Whole suite, Node tests, build; commit**: `git commit -m "Device remote: docs and device check"`.
