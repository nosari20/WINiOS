# Terminal panel Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Terminal tab in the bottom panel of the app's IDE, running PowerShell and bash (WSL) terminals in the project folder.

**Architecture:** Each shell runs under a Windows pseudo-console (`CreatePseudoConsole`), in a kill-on-close job object, owned by a window-level `TerminalSessions` service. One WebView2 shows every terminal with xterm.js, served from the editor's unpacked assets (same host name and WebView2 environment as the Monaco page). JSON messages carry output, input, sizes, clipboard and app shortcuts.

**Tech Stack:** WinUI 3 / .NET 10, Win32 interop (kernel32), WebView2, xterm.js (`@xterm/xterm` + `@xterm/addon-fit`, MIT, fetched from npm at build like Monaco), xunit, `node --test`.

**Spec:** `docs/design/2026-12-11-terminal-panel.md`

**Branch:** `terminal-panel`, from `device-remote` (it needs that branch's Terminal menu and `TerminalLaunch`).

## Global Constraints

- Executables are always absolute paths, never resolved against the project folder (`device-remote` Ruling U): wsl.exe and powershell.exe from `%SystemRoot%\System32`, pwsh.exe and wt.exe from absolute PATH entries other than the project folder, wt.exe first from `%LOCALAPPDATA%\Microsoft\WindowsApps`.
- bash never runs with `-u root`; it runs as the distro's default user, with `USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd`, as a login bash (`bash -l`).
- Terminals start in `Settings.ProjectPath`; with no project (empty or missing folder): PowerShell in `%USERPROFILE%`, bash with `--cd ~`.
- Keys (rule A): app commands keep F-keys with any modifiers, every Ctrl+Shift and Alt+Shift chord, Ctrl+Tab / Ctrl+Shift+Tab, Ctrl+J, Ctrl+`, Ctrl+digit, Ctrl+, and Ctrl+. — every other key goes to the shell, including Ctrl+Alt (AltGr) keys.
- Ctrl+C copies when text is selected, else goes to the shell; Ctrl+V pastes. Ctrl+Shift+C / Ctrl+Shift+V do the same when the app doesn't bind them.
- New command ids: `toggle-terminal` (default key Ctrl+`), `terminal-new-powershell`, `terminal-new-bash`. Existing `terminal-powershell` / `terminal-bash` are relabelled "Open PowerShell window here" / "Open bash window here".
- Tab names: "PowerShell N" / "bash N", N counting up per kind from 1 for the app's lifetime.
- Exit code 0 closes the tab; any other code keeps it with the line `[exited with code N]`; a start failure keeps it with `[could not start: <message>]`. No terminal left → "No terminal" with *New PowerShell* and *New bash* buttons.
- Scrollback 10,000 lines; font `'Cascadia Mono', Consolas, monospace` at `Settings.EditorFontSize`; light/dark with the app theme.
- Nothing fetched at run time; xterm.js pinned by version and integrity hash in `IosDevSetup.csproj`, its LICENSE embedded with it.
- Tests use made-up paths and names, never the user's.
- Never launch the user's app copies, Windows Terminal or anything in WSL from tests; integration tests use `%SystemRoot%\System32\cmd.exe` only.

## Review Focus

1. **A command flooding output** (`yes`, `cat` of a large file, `Get-ChildItem -Recurse C:\`). Expected: the app stays responsive and the shell slows down instead of memory growing. Test: Task 2 `Output_waits_when_full_and_takes_in_bounded_slices`.
2. **Characters split across reads or slices** (accented letters, emoji, box drawing from `ls --color`, PowerShell's prompt glyphs). Expected: never a `�` or a broken surrogate. Tests: Task 2 `Output_keeps_a_character_split_across_reads` and `Output_never_ends_a_slice_inside_a_surrogate_pair`.
3. **French AZERTY: AltGr chords** (`@ # { [ | \` are Ctrl+Alt+key). Expected: they type the character in the shell, never run an app command or get dropped. Tests: Task 3 `Ctrl_alt_keys_go_to_the_shell` and Task 4 `altgr character goes to the shell`.
4. **A shell that fails or exits** (WSL distro removed, `exit 3`, pwsh missing). Expected: the tab stays with a readable last line; nothing hangs. Test: Task 2 `Session_reports_the_exit_code`.
5. **Closing a terminal or the app while a child runs** (`ping -t`, `sleep 1000`, a build). Expected: every process started in it ends. Test: Task 2 `Closing_a_session_ends_its_children`.

---

### Task 1: Shell paths and command lines

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/ShellPaths.cs`
- Modify: `windows/IosDevSetup/Services/Parsing/TerminalLaunch.cs`, `windows/IosDevSetup/MainWindow.xaml.cs` (`OpenShellHere`, `WindowsTerminalPath`, `FindOnPath` move out), `windows/IosDevSetup/MainWindow.xaml` (Terminal menu labels), palette labels in `MainWindow.xaml.cs`
- Test: `windows/IosDevSetup.Tests/ShellPathsTests.cs`, `windows/IosDevSetup.Tests/TerminalLaunchTests.cs`

**Interfaces:**
- Produces: `public sealed record ShellPaths(string? Wt, string? Pwsh, string PowerShell, string Wsl)` with `public static ShellPaths Resolve(string? systemRoot, string? localAppData, string? path, string? projectFolder, Func<string, bool> fileExists)` and `public static ShellPaths Current(string? projectFolder)` (real environment and `File.Exists`).
- Produces: `TerminalLaunch.BuildEmbedded(TerminalKind kind, string? folder, string distro, ShellPaths paths, string homeFolder) -> (string FileName, string Arguments, string WorkingDirectory)`.
- Changes: `TerminalLaunch.Build(TerminalKind kind, string folder, string distro, ShellPaths paths)` (the four path parameters become one record).

- [ ] **Step 1: Write the failing tests**

`ShellPathsTests`:
- `Wsl_and_powershell_come_from_system32`: systemRoot `C:\Windows` → `Wsl == @"C:\Windows\System32\wsl.exe"`, `PowerShell == @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"`.
- `Wt_prefers_the_windowsapps_alias`: localAppData `C:\U\AppData\Local`, alias exists → `Wt == @"C:\U\AppData\Local\Microsoft\WindowsApps\wt.exe"`.
- `Empty_localappdata_never_gives_a_relative_wt` (ledger minor from `device-remote`): localAppData `""`, fileExists returns true for everything, path `""` → `Wt == null`.
- `Path_skips_relative_empty_and_project_entries`: path `".;;C:\proj;C:\tools"`, project `C:\proj`, pwsh exists in all three → `Pwsh == @"C:\tools\pwsh.exe"`.
- `Every_resolved_path_is_rooted`: for a mix of inputs, every non-null path satisfies `Path.IsPathRooted`.

`TerminalLaunchTests` (add):
- `Bash_gets_the_bridge_and_a_login_shell` (external and embedded): arguments end with `-- env USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd bash -l`; never contain `-u`.
- `Embedded_powershell_starts_in_the_project`: `BuildEmbedded(PowerShell, @"C:\p\App", "Ubuntu", paths, @"C:\Users\x")` → `(pwsh-or-powershell path, "-NoLogo", @"C:\p\App")`.
- `Embedded_without_project_starts_at_home`: folder `null` → PowerShell working directory `C:\Users\x`; bash arguments contain `--cd ~`.
- `Embedded_bash_works_from_home_on_windows`: bash's `WorkingDirectory` is `homeFolder` (the Linux folder comes from `--cd`), project on `\\wsl.localhost\Ubuntu\root\proj` → `--cd "/root/proj"`.
- Existing tests move to the `ShellPaths` parameter unchanged in their expectations, apart from the new bash tail.

- [ ] **Step 2: Run them; expect compile failures (no `ShellPaths`, no `BuildEmbedded`)**

Run: `dotnet test windows/IosDevSetup.Tests --filter "FullyQualifiedName~ShellPaths|FullyQualifiedName~TerminalLaunch"`
Expected: FAIL (build errors naming `ShellPaths` and `BuildEmbedded`).

- [ ] **Step 3: Implement `ShellPaths` and `BuildEmbedded`; switch `MainWindow.OpenShellHere` to `ShellPaths.Current(folder)` and delete its private resolvers; relabel the two menu items and palette entries to "Open PowerShell window here" / "Open bash window here" ("Terminal: Open PowerShell window here", "Terminal: Open bash window here")**

`Resolve` skips a base folder that is null, empty or not rooted, and returns only rooted paths.

- [ ] **Step 4: Run the tests; expect PASS. Then `dotnet build windows/IosDevSetup -c Debug -v q -nologo`: 0 warnings, 0 errors.**

- [ ] **Step 5: Commit** — `git commit -m "Terminal: shell paths in one place, bash sees the iPad bridge"`

---

### Task 2: Pseudo-console sessions

**Files:**
- Create: `windows/IosDevSetup/Services/Terminal/PseudoConsoleNative.cs` (P/Invoke only), `ProcessJob.cs`, `TerminalSession.cs`, `TerminalOutput.cs`, `TerminalText.cs`
- Modify: `windows/IosDevSetup.Tests/IosDevSetup.Tests.csproj` (link `..\IosDevSetup\Services\Terminal\**\*.cs` except `TerminalBridge.cs`, which Task 5 adds)
- Test: `windows/IosDevSetup.Tests/TerminalOutputTests.cs`, `windows/IosDevSetup.Tests/TerminalSessionTests.cs`

**Interfaces:**
- Produces: `sealed class ProcessJob : IDisposable` — `ProcessJob()` creates a job with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`; `void Add(SafeProcessHandle process)`; `IReadOnlyList<int> ProcessIds()`. One instance lives for the app (`ProcessJob.Shared`).
- Produces: `sealed class TerminalOutput` — `TerminalOutput(int maxPending = 262144)`; `bool Append(ReadOnlySpan<byte> utf8)` (false once pending text reaches `maxPending`); `string Take(int max = 65536)`; `bool WaitForRoom(TimeSpan timeout)`.
- Produces: `sealed class TerminalSession : IDisposable` — `static TerminalSession Start(string fileName, string arguments, string workingDirectory, short cols, short rows, ProcessJob job)` (throws `Win32Exception` when the process can't start); `TerminalOutput Output`; `event Action<int>? Exited` (raised on a background thread with the exit code); `bool HasExited`; `void Write(string text)`; `void Resize(short cols, short rows)`; `void Dispose()` (closes the pseudo-console, waits up to 2 s, then terminates the process tree through a per-session job).
- Produces: `static class TerminalText` — `string ExitLine(int code)` → `"\r\n[exited with code {code}]\r\n"`; `string StartFailedLine(string message)` → `"[could not start: {message}]\r\n"`; `string DisplayRestartedLine` → `"[display restarted]\r\n"`.

- [ ] **Step 1: Write the failing tests**

`TerminalOutputTests`:
- `Output_keeps_a_character_split_across_reads`: append `"é"`'s two UTF-8 bytes in two calls, then `"🙂"`'s four bytes as 1+3 → `Take()` returns `"é🙂"`.
- `Output_never_ends_a_slice_inside_a_surrogate_pair`: append `"a🙂"`, `Take(2)` returns `"a"`, next `Take()` returns `"🙂"`.
- `Output_waits_when_full_and_takes_in_bounded_slices`: `maxPending` 10; appending 12 ASCII bytes returns false; `Take(5)` returns 5 chars; `WaitForRoom(TimeSpan.Zero)` is true once pending is below 10.

`TerminalSessionTests` (Windows-only; `cmd = Environment.SystemDirectory + @"\cmd.exe"`):
- `Session_prints_and_reports_exit_code_zero`: `Start(cmd, "/c echo hello", tempDir, 80, 24, job)`; within 10 s `Exited` gives 0 and the accumulated output contains `"hello"`.
- `Session_reports_the_exit_code`: `"/c exit 3"` → `Exited` gives 3.
- `Resizing_a_live_session_works`: `"/k"`; `Resize(120, 40)` doesn't throw; `Dispose()` ends it (`HasExited` within 3 s).
- `Closing_a_session_ends_its_children`: `"/c ping -n 30 127.0.0.1"`; wait until `job.ProcessIds().Count >= 2`; `Dispose()`; within 3 s none of those ids is a running process.
- `Missing_program_throws`: `Start(@"C:\nope\none.exe", "", tempDir, 80, 24, job)` throws `Win32Exception`.
- `Text_lines`: `ExitLine(1) == "\r\n[exited with code 1]\r\n"`, `StartFailedLine("x") == "[could not start: x]\r\n"`.

- [ ] **Step 2: Run them; expect build errors for the missing types**

Run: `dotnet test windows/IosDevSetup.Tests --filter "FullyQualifiedName~TerminalOutput|FullyQualifiedName~TerminalSession"`

- [ ] **Step 3: Implement**

`Start`: two anonymous pipes; `CreatePseudoConsole(size, inputRead, outputWrite, 0, out hpc)`; `STARTUPINFOEX` with `PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE`; `CreateProcessW(fileName, "\"" + fileName + "\" " + arguments, …, EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT, null env (inherit), workingDirectory)`; add the process to the shared job and to its own per-session job (nested jobs, Windows 8+), then `ResumeThread`. A reader thread loops `ReadFile` → `Output.Append`, and when `Append` returns false waits on `WaitForRoom` before reading again (that is the back-pressure). Another wait raises `Exited` with `GetExitCodeProcess`. `Dispose` is idempotent.

- [ ] **Step 4: Run; expect PASS. Whole suite: `dotnet test windows/IosDevSetup.Tests` all green.**

- [ ] **Step 5: Commit** — `git commit -m "Terminal: pseudo-console sessions in a kill-on-close job"`

---

### Task 3: Keys for the terminal (rule A)

**Files:**
- Modify: `windows/IosDevSetup/Services/Parsing/KeyChord.cs`
- Test: `windows/IosDevSetup.Tests/KeybindingsTests.cs` (or the file holding `ForScreen` tests)

**Interfaces:**
- Produces: `public static bool KeyChord.StaysWithAppInTerminal(KeyChord key)`; `public IReadOnlyList<(DomChord Chord, string Command)> Keybindings.ForTerminal()` (bindings with `StaysWithAppInTerminal`); default binding `("Ctrl+`", "toggle-terminal")`.

- [ ] **Step 1: Write the failing tests**

- `App_keeps_its_keys_in_the_terminal` (theory, all true): `F5`, `Shift+F5`, `Ctrl+F5`, `Ctrl+Shift+B`, `Ctrl+Shift+P`, `Alt+Shift+O`, `Ctrl+Tab`, `Ctrl+Shift+Tab`, `Ctrl+J`, ``Ctrl+` ``, `Ctrl+1`, `Ctrl+5`, `Ctrl+,`, `Ctrl+.`.
- `Shell_gets_its_keys` (theory, all false): `Ctrl+R`, `Ctrl+W`, `Ctrl+U`, `Ctrl+B`, `Ctrl+P`, `Ctrl+C`, `Ctrl+V`, `Alt+B`, `Alt+.`, `Alt+1`, `Ctrl+[`, `Ctrl+/`, `Ctrl+Space`, `Ctrl+Enter`, `Ctrl+Left`, `Alt+Left`.
- `Ctrl_alt_keys_go_to_the_shell`: `Ctrl+Alt+2`, `Ctrl+Alt+E`, `Ctrl+Alt+0` → false.
- `For_terminal_follows_the_rule_for_user_bindings`: a user binding `Ctrl+K → build` is absent from `ForTerminal()`, a user binding `Ctrl+Shift+K → build` is present; default `run` appears only via `F5`.
- `Ctrl_backquote_toggles_the_terminal`: defaults contain `Ctrl+`` → toggle-terminal`.

- [ ] **Step 2: Run; expect FAIL (missing members)**

Run: `dotnet test windows/IosDevSetup.Tests --filter "FullyQualifiedName~Keybindings|FullyQualifiedName~KeyChord"`

- [ ] **Step 3: Implement** — F-keys are virtual keys 0x70–0x87; Ctrl+Alt (with or without Shift) and not an F-key → false before the Shift checks.

- [ ] **Step 4: Run; expect PASS; whole suite green.**

- [ ] **Step 5: Commit** — `git commit -m "Terminal: which shortcuts stay with the app in a terminal"`

---

### Task 4: The terminal page and xterm.js

**Files:**
- Create: `windows/IosDevSetup/Terminal/terminal.html`, `terminal.js`, `terminal-core.js`, `terminal.css`
- Create: `windows/IosDevSetup/Services/Terminal/TerminalProtocol.cs`
- Modify: `windows/IosDevSetup/IosDevSetup.csproj` (a `FetchXterm` target like `FetchMonaco`; embedded resources `terminal/…`), `windows/IosDevSetup/Services/Editor/EditorAssets.cs` (also unpacks `terminal/` resources into a `terminal` subfolder), `windows/IosDevSetup/Services/Editor/EditorHost.cs` (`TerminalPageUrl = Origin + "/terminal/terminal.html"`)
- Test: `windows/IosDevSetup.Tests/Js/terminal-core.test.js`, `windows/IosDevSetup.Tests/TerminalProtocolTests.cs`, `windows/IosDevSetup.Tests/EditorAssetsTests.cs`

**Interfaces:**
- Produces (page ⇄ host JSON, `t` is the type):
  - host → page: `{t:"init", theme, fontSize, keys:[{keyCode,ctrl,shift,alt,command}]}`, `{t:"open", id, name}`, `{t:"show", id}`, `{t:"out", id, data}`, `{t:"close", id}`, `{t:"clear", id}`, `{t:"paste", id, text}`, `{t:"theme", theme}`, `{t:"focus"}`.
  - page → host: `{t:"ready"}`, `{t:"in", id, data}`, `{t:"size", id, cols, rows}`, `{t:"cmd", command}`, `{t:"copy", text}`, `{t:"pasteRequest", id}`.
- Produces: `static class TerminalProtocol` with a builder per host→page message (`Init`, `Open`, `Show`, `Out`, `Close`, `Clear`, `Paste`, `Theme`, `Focus`, each returning the JSON string) and `TerminalEvent? Parse(string json)` returning records `Ready`, `Input(string Id, string Data)`, `Size(string Id, int Cols, int Rows)`, `Command(string Name)`, `Copy(string Text)`, `PasteRequest(string Id)`; anything else → null.
- Produces: `TerminalCore.routeKey(event, shortcuts, hasSelection)` in `terminal-core.js` → `{kind:"app", command}` | `{kind:"copy"}` | `{kind:"paste"}` | `{kind:"shell"}`; exported like `screen-core.js` (globalThis + module.exports).

- [ ] **Step 1: Write the failing tests**

`terminal-core.test.js`:
- `app chord runs the app command`: shortcuts `[{keyCode:116,ctrl:false,shift:false,alt:false,command:"run"}]`, keydown F5 → `{kind:"app", command:"run"}`.
- `ctrl+c copies only with a selection`: Ctrl+C with `hasSelection` true → copy; false → shell.
- `ctrl+v pastes`: → paste. `ctrl+shift+c and ctrl+shift+v copy and paste unless bound`: unbound → copy (with selection) / paste; bound in shortcuts → app.
- `altgr character goes to the shell`: `{key:"@", keyCode:48, ctrlKey:true, altKey:true}` with a shortcut on `Ctrl+0` present → shell.
- `other keys go to the shell`: Ctrl+R, Alt+B → shell.

`TerminalProtocolTests`: each builder's JSON parses back with the same fields (`Out("t1", "a\"b\n")` keeps the quote and newline); `Parse` of each page message gives the matching record; `Parse("{\"t\":\"nope\"}")`, malformed JSON and a missing `id` → null.

`EditorAssetsTests` (add): `Terminal_page_is_unpacked_next_to_the_editor` — resources `terminal/terminal.html` and `terminal/xterm.js` end up in `<folder>\terminal\`.

- [ ] **Step 2: Run them; expect FAIL**

Run: `node --test "windows/IosDevSetup.Tests/Js/*.test.js"` and `dotnet test windows/IosDevSetup.Tests --filter "FullyQualifiedName~TerminalProtocol|FullyQualifiedName~EditorAssets"`

- [ ] **Step 3: Implement**

- `FetchXterm`: downloads `@xterm/xterm` and `@xterm/addon-fit` tarballs (current versions, pinned with `sha512-` integrity checked like Monaco's), keeps `lib/xterm.js`, `css/xterm.css`, `lib/addon-fit.js` and both `LICENSE` files, embedded as `terminal/xterm.js`, `terminal/xterm.css`, `terminal/addon-fit.js`, `terminal/xterm-LICENSE`, `terminal/addon-fit-LICENSE`. `Terminal\*.*` embedded as `terminal/%(Filename)%(Extension)`.
- `terminal.html`: strict CSP (`default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'`), loads xterm, addon-fit, terminal-core, terminal.js.
- `terminal.js`: one `Terminal` per `open` (scrollback 10000, font from `init`), only the shown one visible, fit on resize → `size`; `attachCustomKeyEventHandler` calls `routeKey` (app → post `cmd` and return false; copy → post `copy` with the selection; paste → post `pasteRequest`); `onData` → `in`; `paste` → `term.paste(text)`; dark and light xterm themes matching the app's panel colors.

- [ ] **Step 4: Run; expect PASS. Build: 0 warnings (the fetch runs once).**

- [ ] **Step 5: Commit** — `git commit -m "Terminal: the xterm.js page and its messages"`

---

### Task 5: The Terminal view

**Files:**
- Create: `windows/IosDevSetup/Services/Terminal/TerminalBridge.cs`, `windows/IosDevSetup/Services/Terminal/TerminalSessions.cs`, `windows/IosDevSetup/Controls/TerminalView.xaml(.cs)`
- Test: `windows/IosDevSetup.Tests/TerminalSessionsTests.cs`

**Interfaces:**
- Consumes: `ShellPaths`, `TerminalLaunch.BuildEmbedded` (Task 1); `TerminalSession`, `ProcessJob.Shared`, `TerminalText` (Task 2); `TerminalProtocol`, `EditorHost.TerminalPageUrl` (Task 4).
- Produces: `TerminalBridge` — like `EditorBridge` (same lock-down; only `TerminalPageUrl` may load; messages only from that page) and created with `CoreWebView2Environment.CreateWithOptionsAsync(null, <DataDir>\editor\webview, AdditionalBrowserArguments = EditorHost.BrowserArguments)` so it shares the editor's browser process; `Task<bool> StartAsync(string assetsFolder, string userDataFolder)`, `void Post(string json)`, `event EventHandler<TerminalEvent>? Received`, `event EventHandler? Failed`.
- Produces: `TerminalSessions` (window-level, `TerminalSessions.Shared`) — `TerminalTab Open(TerminalKind kind)`; `IReadOnlyList<TerminalTab> Tabs`; `void Close(string id)`; `void CloseAll()`; `event Action<TerminalTab>? Added, Removed, Changed`; `static string NameFor(TerminalKind kind, int number)` → `"PowerShell 1"` / `"bash 1"`. `TerminalTab`: `Id`, `Name`, `Kind`, `TerminalSession? Session`, `int? ExitCode`, `string? StartError`.
- Produces: `TerminalView` — `IReadOnlyList<(DomChord Chord, string Command)> Keys { get; set; }` (like `DeviceScreenView.Keys`), `Action<string>? RunCommand`, `bool HasKeyboardFocus`, `void NewTerminal(TerminalKind kind)`, `void FocusCurrent()`, `void ClearCurrent()`.

- [ ] **Step 1: Write the failing tests** (`TerminalSessionsTests`, pure parts)

- `Names_count_per_kind`: `NameFor(PowerShell, 1) == "PowerShell 1"`, `NameFor(Bash, 2) == "bash 2"`.
- `Numbers_keep_counting_after_a_close`: open PowerShell twice, close the first, open again → names `PowerShell 1`, `PowerShell 2`, `PowerShell 3` (use a `TerminalSessions` built with a fake starter `Func<TerminalKind, TerminalSession?>` through an internal constructor).
- `Exit_zero_removes_the_tab_other_codes_keep_it`: drive the internal `OnExited(tab, 0)` → `Removed` raised; `OnExited(tab, 2)` → tab kept, `ExitCode == 2`, `Changed` raised.
- `Start_failure_keeps_a_tab_with_the_error`: starter throws `Win32Exception("not found")` → tab kept, `StartError == "not found"`.

- [ ] **Step 2: Run; expect FAIL.** `dotnet test windows/IosDevSetup.Tests --filter FullyQualifiedName~TerminalSessions`

- [ ] **Step 3: Implement**

- `TerminalSessions.Open` resolves `ShellPaths.Current(project)`, calls `BuildEmbedded`, starts at 80×24 (the page's first `size` resizes it), and marshals `Exited` to the UI thread.
- `TerminalView`: header row of tab buttons (name + `×`), a `+` SplitButton (click → PowerShell; flyout → PowerShell / bash), the WebView2, and the empty state ("No terminal", *New PowerShell*, *New bash*). A `DispatcherQueueTimer` at 16 ms posts `Out` with `Take(65536)` per session that has pending text. `ExitCode`/`StartError` tabs get `TerminalText` lines written to their xterm. `Failed` from the bridge (`EditorHost.LosesPage`) reloads the page, re-opens every live tab and writes `DisplayRestartedLine`. `copy` sets the clipboard; `pasteRequest` reads clipboard text and posts `Paste`. `cmd` calls `RunCommand`. Theme and font follow the app (`Settings.Theme`, `Settings.EditorFontSize`). Without WebView2 the view shows "The terminal needs the WebView2 runtime" and the Terminal menu's window commands still work.

- [ ] **Step 4: Run; expect PASS; whole suite green; build 0/0.**

- [ ] **Step 5: Commit** — `git commit -m "Terminal: the Terminal view with tabs"`

---

### Task 6: In the window

**Files:**
- Modify: `windows/IosDevSetup/MainWindow.xaml` (a `TerminalTab` SelectorBarItem Tag `terminal` after Monitor; `controls:TerminalView x:Name="TerminalPanel"` in `DockContent`; Terminal menu: *New PowerShell terminal*, *New bash terminal*, separator, the two window commands), `windows/IosDevSetup/MainWindow.xaml.cs` (`DockTabs_SelectionChanged`, `ClearDock_Click` case `terminal` → `TerminalPanel.ClearCurrent()`, palette entries, `RunCommandCoreAsync` cases, `TerminalPanel.Keys`/`RunCommand` wiring from `_keys.ForTerminal()`, `TerminalSessions.Shared.CloseAll()` in the Closed handler), `docs/how-it-works.md` (Terminals section: the panel), `README.md` (feature line)

**Interfaces:**
- Consumes: `TerminalView` (Task 5), `Keybindings.ForTerminal()` and `toggle-terminal` (Task 3).

- [ ] **Step 1: Wire it**

- Palette: `new("toggle-terminal", "View: Terminal", "")`, `new("terminal-new-powershell", "Terminal: New PowerShell terminal", "")`, `new("terminal-new-bash", "Terminal: New bash terminal", "")` (the shortcut column comes from the keybindings like the others).
- `toggle-terminal`: if `TerminalPanel.HasKeyboardFocus` → hide the panel (as `toggle-panel` does); else show the panel, select the Terminal tab, `NewTerminal(PowerShell)` when there are no tabs, `FocusCurrent()`.
- `terminal-new-*`: show the panel on the Terminal tab, `NewTerminal(kind)`, focus it.
- Docs: how-it-works "Terminals" gains the panel (tabs, keys rule A, Ctrl+`, bash sees the iPad, everything ends with the app); README one line.

- [ ] **Step 2: Verify**

Run: `dotnet build windows/IosDevSetup -c Debug -v q -nologo` → 0 warnings, 0 errors; `dotnet test windows/IosDevSetup.Tests` → all pass; `node --test "windows/IosDevSetup.Tests/Js/*.test.js"` → all pass.

- [ ] **Step 3: Commit** — `git commit -m "Terminal: the Terminal tab, its commands and Ctrl+\`"`

---

### Task 7: By hand

- [ ] **Step 1:** In a test copy of the app (own data folder; `IOSDEVSETUP_NO_BRIDGE=1` when another copy runs), the user checks the spec's "By hand" list: pwsh and bash in the project folder; colors, Tab completion, Ctrl+R, nano/vim; AltGr characters on AZERTY; `xtool devices` and `pymobiledevice3 usbmux list` from bash see the iPad; `yes` floods without freezing the app; F5 and Ctrl+Shift+P work from a terminal; `exit 3` keeps the tab.
- [ ] **Step 2:** The controller checks, read-only: after closing a terminal running `sleep 1000`, and after closing the app, `wsl.exe -e sh -c "pgrep -fa '[s]leep 1000|[b]ash -l'"` shows nothing from the terminals; `Get-Process pwsh` shows no new instance left. Results go in the ledger.
- [ ] **Step 3:** Spec Status → built; commit `git commit -m "Terminal panel: checked by hand"`.
