# Quick edit: a built-in code editor (step 1)

Status: proposed, 2026-12-10. Step 2 (code completion through sourcekit-lsp) is out of scope here.

## Why

Today every file opens in VS Code (or the editor set in Settings). The common loop is: build fails, double-click
the error, switch to VS Code, fix one line, switch back, build again. Quick edit keeps that loop in one window:
the file opens next to the Issues panel, the error is underlined at its line, Ctrl+S then Ctrl+B (or F5) builds.

VS Code stays the editor for writing code: it has completion, refactoring, git and extensions. Quick edit is for
reading code from the panels and making small fixes.

## Goals

- Open a project file in the window, at a line and column, from everything that opens files today: Issues,
  Tests, Crashes, Console links, the explorer, the palette, Package.swift from the Project page.
- Edit with a real code editor: Swift highlighting, undo, find and replace, go to line, multi-cursor,
  bracket matching, auto-indent.
- Show the last build's errors and warnings as squiggles in the file, with the message on hover.
- Save (Ctrl+S, Save all). Build and Run save the open files first, like Xcode.
- Never lose an edit: unsaved changes survive switching tabs and views, are asked about on close, and a file
  changed on disk while edited is never silently overwritten.
- Hand off to VS Code from any open file, at the same line.

## Non-goals (step 1)

- Code completion, hover documentation, go to definition, rename (step 2, sourcekit-lsp).
- Search across files, git, split editors, formatting, snippets, a debugger.
- Editing files outside the open project. They open read-only (crash frames and logs can point anywhere).
- Replacing VS Code as the main editor.

## Anti-goals: failure even if it works

- Losing or corrupting a user's file (wrong encoding, line endings flipped, a partial write, an overwritten
  change made in VS Code).
- The editor reaching the network, loading anything from a project file as code, or navigating anywhere.
- The app starting slower: the editor loads on first use only.
- App shortcuts (F5, Ctrl+B, Ctrl+Shift+P, F8) that stop working while typing.

## Constraints

- WinUI 3, .NET 10, one trimmed self-contained `.exe`. WebView2 is already a dependency
  (Microsoft.Web.WebView2 1.0.3719.77, through Microsoft.WindowsAppSDK.WinUI 2.7.2); its runtime ships with
  Windows 11 and is usually present on Windows 10.
- Size budget: the exe grows by at most 5 MB. Memory: at most about 150 MB more while the editor is open.
  First open of the editor: under 1.5 s on a normal PC; later files open instantly.
- Every path shown or opened goes through `LocalPath.IsSafe`, as `EditorLauncher.OpenFile` does today.
- Screenshot mode (`IOSDEVSETUP_SCREENSHOTS=1`) must not show personal paths in the editor's tabs or title.

## Approaches considered

1. **Monaco in WebView2 (chosen).** VS Code's editor component, MIT licensed, with a Swift tokenizer built in.
   Mature editing, accessibility (screen reader mode) and IME. Step 2 can add a language client on top. Costs
   a browser process (memory) and a keyboard boundary (see Shortcuts).
2. **A native editor control** (a WinUI 3 port of Scintilla). Lighter, no browser, but young, a C++ component
   in a trimmed single-file app, and completion UI would have to be built for step 2.
3. **Full VS Code in a panel** (openvscode-server in WSL shown in WebView2). Everything at once, but a Node
   server of about 200 MB, two IDEs nested, extensions only from Open VSX, and shortcut conflicts everywhere.

The user asked for "a real editor" with VS Code kept as the main one, and left the choice of how to me.

## Design

### Where it lives

A new **Editor** view in the middle of the window, beside Project, Screen, Device, Environment and Settings,
with a tab per open file (WinUI `TabView`). Opening a file shows the Editor view. The explorer, the panels below
and the status bar stay as they are, so a fix happens between the file and the Issues panel.

```
 File  Product  Device  View  Help                               Tally - iOS Dev Setup
 [> Run] [#] [Build] | Tally v  Debug v > iPad v   [ Build failed: 1 error ]     [Apple ID v]
+----+----------------+---------------------------------------------------------------+
| P  | EXPLORER       | ContentView.swift x | Tally.swift *  |        [Open in VS Code] |
| S  | v Sources      |  14     Button("Add") {                                       |
| D  |   v Tally      |  15         withAnimation {                                   |
| E  |     Content... |  16             tally.add()                                   |
| C  |     TallyApp.. |                     ~~~ value of type 'Tally' has no member   |
|    |   v TallyCore  |  17         }                                                 |
|    | Package.swift  +---------------------------------------------------------------+
|    | xtool.yml      | Output  Issues (2)  Tests  Device log  Console  Crashes       |
+----+----------------+---------------------------------------------------------------+
```

(C is the Editor view's entry in the navigation rail; `*` marks unsaved changes.)

### Which editor opens a file

`EditorLauncher.OpenFile(file, line, column)` stays the single entry point. A setting, **Settings > Editor >
Open files in**: "Built-in editor" (default) or "VS Code / the editor set below". With the built-in editor:

- Files inside the open project open editable. Files elsewhere, under `.build/` or `xtool/`, open read-only
  with a bar saying why.
- Binary files, files over 2 MB and files that aren't valid UTF-8 or UTF-16 go to the external editor instead.
- "Open in VS Code" (tab toolbar and palette, with a shortcut the builder picks) opens the same file at the
  cursor's line, saving first if it has unsaved changes.
- `OpenFolder` is unchanged (it opens VS Code with the project).

Default "Built-in editor" is my call: the feature is the point of the change, and it's one setting to go back.

### Files: reading and saving without damage

- Read: detect UTF-8 with or without BOM, UTF-16 LE/BE with BOM. Line endings: keep the file's own (LF or
  CRLF, the first one found; mixed files keep the majority and say so in the tab's tooltip).
- Save: write the same encoding, BOM and line endings; write to a temporary file in the same folder, then
  replace (no partial file if the app dies mid-write). Keep the file's attributes.
- Ctrl+S saves the tab; "Save all" in the File menu; Build, Run, Test and Export .ipa save all first. The
  existing "Build when a Swift file is saved" setting applies to saves from here too.
- Changed on disk (VS Code, git, a script): a tab without changes reloads, keeping the cursor and scroll. A tab
  with changes shows a bar: "Changed on disk: Reload (lose mine) / Keep mine (overwrite on save) / Compare"
  (Compare uses Monaco's diff editor, read-only). Deleted on disk: the tab says so and Save recreates it.
- Closing a tab, the project or the window with unsaved changes asks: Save / Don't save / Cancel.
- Reopening a project restores its open tabs (paths and cursor positions, in settings.json; never contents).

### Issues in the file

- After each build, the Issues parser's issues for files that are open become Monaco markers (error,
  warning; notes as information). Opening a file later applies its issues too.
- Markers stay where they were put until the next build (Xcode does the same); editing the line doesn't hide
  them. The Issues panel and the editor select the same issue: F8 goes to the next one in both.
- Failed test expectations (Tests panel) show as error markers too, cleared by the next test run.

### Shortcuts across the browser boundary

While Monaco has focus, keystrokes go to the browser, not to WinUI's keyboard accelerators. So:

- The host sends the page the app's shortcut table (from `Keybindings`, including the user's
  `keybindings.json`). The page listens to keydown in the capture phase; a chord in the table is stopped there
  and posted to the host, which runs the command as if the accelerator had fired.
- The app wins conflicts: Ctrl+Shift+P and F1 are the app's palette (Monaco's own palette isn't used), F8 is next
  issue, Ctrl+B build, F5 run. Monaco keeps editing chords that the app doesn't use (Ctrl+F, Ctrl+H, Ctrl+G,
  Ctrl+Z, Alt+arrows, Ctrl+D...). Ctrl+S is handled by the page and posted as "save".
- Tab indents. Ctrl+M switches Monaco's "Tab moves focus" mode, so keyboard users can leave the editor, and
  F6 moves focus from the editor to the next area of the window (explorer, panels).

### Look

- Theme follows the app's (light, dark, system; live). Font: Cascadia Mono, size from a setting, Ctrl+= and
  Ctrl+- zoom. Compact mode makes the tab strip smaller. Minimap off by default.
- The tab title is the file name; the tooltip and the window title use the path through `ScreenshotMode.Text`.

### Inside the WebView2

- One WebView2 for the whole Editor view, one Monaco editor, one model per open tab (switching tabs swaps the
  model and its saved view state). Created on first use, kept until the project closes.
- Content: an `editor.html` and Monaco's files, from a pinned Monaco version. They're embedded in the exe as a
  zip and unpacked once to `<data folder>\editor\<version>\`, served with
  `SetVirtualHostNameToFolderMapping("editor.iosdevsetup.local", ..., Deny)`. WebView2 starts with
  `--host-resolver-rules="MAP editor.iosdevsetup.local ~NOTFOUND"` (Chromium otherwise waits about 2 s on a
  DNS lookup for the `.local` name before loading the page's files) and `--disable-gpu` (the GPU process is
  about 70 MB; text draws fine in software).
- File contents travel only as messages (`PostWebMessageAsJson` both ways). The page never gets a file URL or
  path it could load, so a project file can't run as code in the editor.
- Locked down: navigation to anything but the editor page is cancelled; new windows are refused; links in code
  aren't clickable (`links: false`); no remote content (Content-Security-Policy `default-src 'self'`); script
  dialogs, the status bar and autofill off; DevTools and the browser context menu only in Debug builds.
  Messages from the page are accepted only from the editor origin and are parsed into fixed types
  (`ready`, `changed`, `save`, `key`, `cursor`, `openExternal`); anything else is ignored.
- No WebView2 runtime: files open in the external editor as today, and Settings says why.

### Accessibility

Monaco's screen reader mode is on when Windows reports a screen reader. Tabs, bars and buttons around the editor
are WinUI controls with names, as in the rest of the app. The Editor view announces "Changed on disk" and
"Saved" through the existing notice mechanism.

## Testing

- Unit tests (xUnit, no UI): encoding and line-ending detection and round trip (UTF-8 with and without BOM,
  UTF-16, LF, CRLF, mixed, no final newline); atomic save; chord table sent to the page (including
  keybindings.json overrides); message parsing (unknown or malformed messages ignored); issue-to-marker
  mapping (1-based lines and columns, issues without a column, files not open); which files open editable,
  read-only or externally.
- In the window, with a side-by-side copy driven by UI Automation and screenshots, on a sample project with
  an error and a failing test: open from Issues lands on the line with the squiggle; edit, Ctrl+B saves and
  builds; F5, Ctrl+Shift+P and F8 work while typing; change the file in VS Code while edited; close with unsaved
  changes; light and dark themes; restart restores tabs.
- No install or run on the device is needed for any of it.

## Left to the builder

- The Monaco version (newest stable) and how it is fetched at build time (pinned version and SHA-256, no Node
  needed) rather than committed.
- The chord for "Open in VS Code", the Editor view's icon, and the settings layout.
- Whether the WebView2 is kept or released when the Editor view is hidden for a long time (memory vs. reopen
  speed); start with kept.
- How many issues per file become markers before it's pointless (a cap of a few hundred is fine).

## Step 2, for later

Completion, hover, go to definition and live errors from sourcekit-lsp in WSL (already installed, and xtool
already writes its iOS SDK configuration): a language client in the page, the app relaying JSON-RPC to the
server over stdio and mapping paths between Windows and WSL. Decide after using step 1.
