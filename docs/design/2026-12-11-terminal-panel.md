# Terminal panel: PowerShell and bash inside the app

Status: built, 2026-12-11 (branch `terminal-panel`, checked by hand). Builds on branch `device-remote` (Terminal menu, `TerminalLaunch`).

## Why

The Terminal menu opens PowerShell or bash in the project folder, but only in a separate window. Running
`git`, `xtool` or a quick script means leaving the IDE for another window and coming back. The terminal should
sit in the IDE, next to the code and the Output, like VS Code's integrated terminal.

## Goals

- A **Terminal** tab in the bottom panel (after Monitor), holding any number of terminals, each its own tab:

  ```
  ┌ Output  Issues  Tests  Log  Console  Crashes  Monitor  Terminal ─────────┐
  │ [PowerShell 1 ×] [bash 1 ×] [+ ▾]                                        │
  │ PS C:\…\MyApp> git status                                          │
  │ On branch main                                                           │
  │ PS C:\…\MyApp> █                                                   │
  └──────────────────────────────────────────────────────────────────────────┘
  ```

  `+` opens a PowerShell terminal; its `▾` picks PowerShell or bash. `×` closes a terminal (ends its shell).
- **A full terminal**: colors, cursor movement, Tab completion, history, Ctrl+R search, and full-screen
  programs (nano, vim, htop, `less`) work as in Windows Terminal.
- **PowerShell**: `pwsh.exe` when installed, else Windows PowerShell — the same choice and the same absolute,
  never-project-relative executable paths as the Terminal menu commands (Ruling U on `device-remote`).
- **bash**: login bash in the app's WSL distro (`Settings.Distro`) as the distro's default user — the app never
  asks for root (`-u root`); a distro whose own default user is root is the user's setup and runs as is —
  with `USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd` set so `xtool` and `pymobiledevice3` use the app's iPad
  bridge, like the app's own WSL commands do.
- Every terminal starts in the project folder (`Settings.ProjectPath`); a project on the WSL share starts bash
  at its Linux path (as `TerminalLaunch` already maps it).
- **Keyboard (rule A, the user's choice):** while a terminal has the focus, plain Ctrl+letter and Alt+letter
  keys go to the shell (Ctrl+R search, Ctrl+W delete word, Ctrl+U clear line, Ctrl+B, Ctrl+P history, Alt+B,
  Alt+.). These stay app commands: F-keys with any modifiers (F5 run, F6, F8, F1), every Ctrl+Shift chord
  (Ctrl+Shift+B build, Ctrl+Shift+P palette, …), every Alt+Shift chord, Ctrl+Tab / Ctrl+Shift+Tab, Ctrl+J
  (panel), Ctrl+` (below), and — my call, since shells make no use of them — Ctrl+digit (Ctrl+1…5 views),
  Ctrl+, (settings) and Ctrl+. (stop). **Everything else goes to the shell**: Ctrl+[ ] / \ _ Space Enter, Ctrl/Alt+arrows,
  Alt+digit, bare Alt. The user's own keybindings.json entries follow the same rule by key shape.
- **Copy and paste:** Ctrl+C copies when text is selected and otherwise goes to the shell (interrupt);
  Ctrl+V pastes. Right-click shows Copy, Paste, Clear.
- **Commands** (Terminal menu and palette):
  - `terminal-new-powershell` "New PowerShell terminal", `terminal-new-bash` "New bash terminal";
  - `toggle-terminal` "Terminal" on **Ctrl+`**: opens the bottom panel on the Terminal tab and focuses the
    current terminal, creating a PowerShell one if there is none; pressed while a terminal has the focus, it
    hides the panel;
  - the existing external commands stay, renamed "Open PowerShell window here" / "Open bash window here".
    The external bash gets the same `USBMUXD_SOCKET_ADDRESS` so it sees the iPad too.
- Terminals **belong to the window**, like the bottom panel itself: they keep running while the panel or tab
  is hidden, another page shows, or another project is opened or the project is closed; switching back shows
  everything printed meanwhile.
- When a shell **exits with code 0** (`exit`), its tab closes. A shell that can't start or exits with another
  code (WSL missing, distro gone, a crash) keeps its tab, showing what it printed and a final line such as
  `[exited with code 1]`, until closed with `×`. With no terminal left, the Terminal tab shows "No terminal"
  with *New PowerShell* and *New bash* buttons.
- Closing the app ends every shell and everything started in it — no `wsl.exe`, `bash` or `pwsh` left behind —
  and so does the app crashing or being ended from Task Manager: every terminal process is put in one
  kill-on-close Windows job object the app holds (my call).
- If the terminal page's WebView2 process fails, the page reloads; the shells keep running and the terminals
  continue from a blank screen with a `[display restarted]` line — earlier output is not replayed (my call:
  rare, and a replay buffer is a component of its own).
- Looks like the app: light or dark with the app theme, the editor's font (`'Cascadia Mono', Consolas,
  monospace`), 10,000 lines of scrollback.

## Non-goals

- Split panes, a terminal in its own window, terminals restored after a restart.
- Other shells or profiles (cmd, other distros, custom command lines), search in the scrollback, clickable
  links — later if wanted.
- Running the app's build or install in a terminal (Output stays where builds print).

## Anti-goals (a failure even if it works)

- An app shortcut the user expects (F5, Ctrl+Shift+P) silently swallowed by the terminal, or a shell key
  (Ctrl+R, Ctrl+W) silently taken by the app outside rule A.
- Leftover `wsl.exe`/bash/pwsh processes after a terminal closes or the app exits.
- bash running as root, or a shell started from an executable planted in the project folder.
- The UI freezing while a command floods output (`cat` of a large file, `yes`).
- Typing feeling slower than in Windows Terminal.

## Constraints

- Windows 10 1809 or later (pseudo-console API); WinUI 3 / .NET 10 app; WebView2 already required by the
  editor (without WebView2, the Terminal tab says so and the external commands still work).
- No new network use at run time: the terminal page and its library are embedded in the exe like Monaco.
- The library is fetched from npm at build time with a pinned version and integrity hash, like Monaco
  (`FetchMonaco` in `IosDevSetup.csproj`); its licence travels with it.
- Personal data stays out of the repo (tests use made-up paths).

## Approaches

1. **Pseudo-console + xterm.js in WebView2 (chosen).** Each shell runs under a Windows pseudo-console
   (`CreatePseudoConsole`, the mechanism Windows Terminal and VS Code use); xterm.js — the terminal component
   VS Code uses, MIT — draws it in a WebView2 page. Full terminal behaviour for both shells (`wsl.exe` works
   under a pseudo-console), and it reuses how the editor page is embedded.
2. **Redirected stdin/stdout into a text view** (like Output). Cheap, but no colors, completion or full-screen
   programs, and PowerShell turns its line editor off without a console. Fails the main goal.
3. **Windows Terminal's own control, or our own renderer in WinUI.** The control isn't published for apps
   like this (unofficial binaries); our own VT renderer is months of work to reach xterm.js. Dropped.

## How it works (decided)

- **Host side** (C#): a window-level `TerminalSessions` service (not a page) owns the list; one
  `TerminalSession` per terminal owns the pseudo-console, the pipes and the process
  (started with `STARTUPINFOEX` + `PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE`, absolute executable, working
  directory = project folder). A reader thread decodes output as UTF-8 (multi-byte characters split across
  reads kept intact) and hands it to the UI thread in batches (about one per frame), never one message per
  read. Input from the page is written to the input pipe; a size change calls `ResizePseudoConsole`. Closing
  a session closes the pseudo-console (the shell gets its hang-up), then ends the process tree if it is still
  there after a short wait.
- **Command lines**: built by a pure, tested helper next to `TerminalLaunch` (same executable resolution,
  same WSL-share mapping), returning executable, arguments, working directory and extra environment.
- **Page** (embedded `Terminal/terminal.html`, `.js`, `.css`): one WebView2 for the whole Terminal tab, one
  xterm instance per terminal (only the current one visible), the fit addon for sizing. Messages are JSON:
  host → page `{t:"out", id, data}`, `{t:"theme", …}`, `{t:"keys", …}`; page → host `{t:"in", id, data}`,
  `{t:"size", id, cols, rows}`, `{t:"cmd", command}` (an app shortcut pressed in the terminal).
- **Keys**: `KeyChord` gets `ForTerminal()` — the bindings rule A passes to the app — sent to the page like
  `ForScreen()` is to the screen page; the page checks them before xterm sees the key.
- **Tabs** are XAML above the WebView2 (like the dock's own tabs), named "PowerShell 1", "bash 2", ….

## Testing

- Unit (C#): command lines for both shells (pwsh present or not, WSL-share project, no project), the
  `USBMUXD_SOCKET_ADDRESS` environment for bash, `ForTerminal()` against rule A (each key in the table above,
  plus a user binding of each shape), the UTF-8 batcher with characters split across reads.
- Integration (C#, Windows only): a session running `cmd.exe /c echo` under a pseudo-console prints the text
  and ends; resizing a live session doesn't fail; closing a session ends its process.
- Page (Node): the key filter (app chords go to the host, the rest to xterm; Ctrl+C with and without a
  selection).
- By hand: pwsh and bash open in the project folder; colors, Tab completion, Ctrl+R, nano/vim; `xtool` and
  `pymobiledevice3` see the iPad from bash; `yes` floods without freezing the app; F5 and Ctrl+Shift+P still
  work from a terminal; after closing the app, `pgrep -fa bash` in WSL shows no terminal shell left.

## Left to the builder

- xterm.js version (current `@xterm/xterm` with `@xterm/addon-fit`), pinned with its integrity hash.
- Whether the terminal WebView2 shares the editor's WebView2 environment (preferred, fewer processes) or has
  its own.
- The exact `wsl.exe` arguments that give a login bash with the variable set; flow control for floods.
- **My calls (the user can override):** `+` defaults to PowerShell; with no project open a terminal starts in
  the user's home folder (PowerShell) or the WSL home (bash) instead of refusing; terminals keep the folder
  they started in when another project is opened; a shell that exits closes its tab.
