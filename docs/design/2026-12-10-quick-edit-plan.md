# Quick edit Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A built-in code editor (Monaco in WebView2) in the app's middle area, for small fixes next to the Issues panel, with build errors as squiggles, while VS Code stays the main editor.

**Architecture:** Pure, unit-tested services in `Services/Editor/` (file reading and atomic saving, open policy, markers, message protocol, asset extraction) and an `EditorView` control that hosts one locked-down WebView2 running one Monaco editor with a model per tab. The host and the page talk only through JSON web messages. Every existing "open file" goes through `EditorLauncher.OpenFile`, which now asks the editor first.

**Tech Stack:** .NET 10, WinUI 3 (WindowsAppSDK 2.7.2, its WebView2 1.0.3719.77), Monaco Editor 0.58.0 AMD build (`min/vs`), xUnit.

**Spec:** `docs/design/2026-12-10-quick-edit.md`

All paths below are relative to `windows/` unless they start with `docs/`. Tests run with
`cd windows/IosDevSetup.Tests && dotnet test --filter "FullyQualifiedName~<Class>"`; the app builds with
`cd windows/IosDevSetup && dotnet build -c Debug -v q -nologo`.

## Global Constraints

- One trimmed, self-contained, single-file exe: `x:Bind` only, source-generated JSON, no reflection-based serialization; classes used from XAML are `partial`.
- Monaco: version `0.58.0`, npm tarball integrity `sha512-Lj5hlfT4zdM5GSG9VxTHslWnwibGBvO6d9Mq/+9zmb1CkTZnib4+uAZUKl1zg+tMHRgY2OGax6hHKZNBtldR1g==`, the whole `package/min/vs` folder plus `LICENSE` and `ThirdPartyNotices.txt`. Downloaded at build time and verified; never committed.
- Size: exe grows by at most 5 MB (the zipped `min/vs` is 4.1 MB). Memory: at most about 150 MB more with the editor open. First open under 1.5 s. Nothing editor-related loads before the first file opens.
- Every path opened or shown passes `LocalPath.IsSafe`. Files over 2 MB (`2 * 1024 * 1024` bytes), binary files and files that aren't UTF-8 or UTF-16 open in the external editor.
- WebView2 lockdown: navigation only to `https://editor.iosdevsetup.local/editor.html`; new windows, downloads and permission requests refused; browser accelerator keys, default context menus, script dialogs, status bar, autofill, password saving, zoom control, swipe navigation and host objects off; DevTools only in Debug builds; messages accepted only from origin `https://editor.iosdevsetup.local`.
- File contents reach the page only in messages, never as a URL or path.
- Screenshot mode: paths shown in tab tooltips and notices go through `ScreenshotMode.Text`.
- Testing never installs or runs anything on the device.
- WSL scripts stay LF. Commits end with the session's `Co-Authored-By` and `Claude-Session` trailers.

## Review Focus

1. **VS Code saves a file that has unsaved changes here.** Expected: nothing is overwritten; the "Changed on disk" bar appears; Save refuses until "Keep mine" is chosen. Test in Task 9 (`Save_is_refused_after_a_conflict_until_keep_mine`).
2. **The project is on a synced or virtual drive (Google Drive) where replacing a file fails.** Expected: the save still lands, no temp file left. Test in Task 1 (`Save_falls_back_when_replace_fails`).
3. **A French (AZERTY) keyboard.** Expected: Ctrl+Shift+P, Ctrl+B and Ctrl+1 typed in the editor do what they do elsewhere in the app. Letters match the typed character, digits the physical key. Test in Task 4 (`Letters_match_the_typed_character_digits_the_key`).
4. **The same file opened from two places with different spellings** (`C:/P/a.swift` from the compiler, `c:\p\.\A.swift` from the explorer). Expected: one tab. Test in Task 2 (`Path_spellings_give_one_key`).
5. **F5 or Ctrl+B pressed while typing.** Expected: the build sees the text on screen, never the old file. Test in Task 8 (`Texts_request_completes_or_times_out`), plus the ordering check in Task 8's verification.

---

### Task 1: Text files: read, detect format, save atomically

**Files:**
- Create: `IosDevSetup/Services/Editor/TextFile.cs`
- Test: `IosDevSetup.Tests/TextFileTests.cs`

**Interfaces:**
- Produces:
  - `public enum TextEncodingKind { Utf8, Utf8Bom, Utf16LE, Utf16BE }`
  - `public sealed record TextFileFormat(TextEncodingKind Encoding, string LineEnding, bool MixedLineEndings)` (`LineEnding` is `"\n"` or `"\r\n"`)
  - `public sealed record TextFileContent(string Text, TextFileFormat Format, DateTime LastWriteUtc, long Length)` (`Text` uses `\n` only)
  - `public static class TextFile` with `public const long MaxBytes = 2 * 1024 * 1024;`, `public static bool TryRead(string path, out TextFileContent? content, out string? refusal)`, `public static void Save(string path, string text, TextFileFormat format)`, `public static (DateTime LastWriteUtc, long Length)? Stamp(string path)`, and the test seam `internal static Action<string, string> Replace { get; set; }` (default `(temp, target) => File.Replace(temp, target, null)`).

- [ ] **Step 1: Write the failing tests** in `TextFileTests` (each in its own temp folder):

```csharp
[Fact] public void Utf8_crlf_round_trips_byte_for_byte()
// file bytes "a\r\nb\r\n" -> Text "a\nb\n", Format (Utf8, "\r\n", false); Save(Text) -> identical bytes
[Fact] public void Bom_and_utf16_keep_their_encoding()
// UTF-8 BOM, UTF-16 LE BOM, UTF-16 BE BOM files: Encoding is Utf8Bom/Utf16LE/Utf16BE; Save of the read text -> identical bytes
[Fact] public void Edited_text_uses_the_files_line_ending()
// CRLF file; Save("a\nc\n") -> bytes "a\r\nc\r\n"
[Fact] public void Mixed_line_endings_keep_the_majority()
// "a\r\nb\r\nc\n" -> LineEnding "\r\n", MixedLineEndings true
[Fact] public void No_newline_and_empty_files_round_trip()
// "abc" -> LineEnding "\n", Save -> "abc"; empty file -> Text "", Save -> 0 bytes
[Fact] public void Binary_invalid_utf8_and_big_files_are_refused()
// "\0" in the first 8 KB -> false, refusal contains "binary"; bytes 0xC3 0x28 -> refusal contains "UTF-8"; MaxBytes + 1 bytes -> refusal contains "2 MB"
[Fact] public void Save_leaves_no_temp_file()
// after Save, the folder holds only the file
[Fact] public void Save_recreates_a_deleted_file()
// read, delete, Save -> file exists with the text
[Fact] public void Save_falls_back_when_replace_fails()
// TextFile.Replace = (_, _) => throw new IOException("virtual drive"); Save -> file has the new text, no temp file; restore Replace in finally
```

- [ ] **Step 2: Run them to verify they fail**: `--filter "FullyQualifiedName~TextFileTests"`. Expected: build error, `TextFile` not defined.

- [ ] **Step 3: Implement `TextFile`.** Detection: BOM first (EF BB BF, FF FE, FE FF); otherwise a strict `UTF8Encoding(false, throwOnInvalidBytes: true)`; NUL in the first 8 KB of a BOM-less file means binary. Line ending: count `\r\n` and lone `\n`, the larger wins, and a tie or no newline gives `"\n"`. Mixed is true when both counts are above zero. Save: convert `\n` to `format.LineEnding` and encode with the BOM if any. Write `.<name>.<guid>.tmp` in the same folder. If the target exists, call `Replace(temp, path)`. If that throws `IOException` or `UnauthorizedAccessException`, `File.Copy(temp, path, true)` then delete the temp. If the target doesn't exist, `File.Move`. Delete the temp in `finally` if it is still there.

- [ ] **Step 4: Run the tests to verify they pass.** Expected: 9 passed.

- [ ] **Step 5: Commit**: `git add IosDevSetup/Services/Editor/TextFile.cs IosDevSetup.Tests/TextFileTests.cs && git commit -m "Read and save text files without changing their format"`

### Task 2: Open policy and tab identity

**Files:**
- Create: `IosDevSetup/Services/Editor/EditorPolicy.cs`
- Test: `IosDevSetup.Tests/EditorPolicyTests.cs`

**Interfaces:**
- Consumes: `LocalPath.IsSafe(string)`.
- Produces: `public enum OpenMode { Editable, ReadOnly, External, Refused }`, `public sealed record OpenDecision(OpenMode Mode, string? Reason)`, `public static class EditorPolicy` with `public static OpenDecision Decide(string path, string? projectRoot)` and `public static string Key(string path)`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Project_files_are_editable()                // <root>\Sources\A.swift -> Editable, Reason null
[Fact] public void Build_output_is_read_only()                 // <root>\.build\x.swift and <root>\xtool\y.plist -> ReadOnly, Reason "Build output: read-only."
[Fact] public void Files_outside_the_project_are_read_only()   // other temp folder; and projectRoot null -> ReadOnly, Reason "Outside the project: read-only."
[Fact] public void Read_only_files_stay_read_only()            // FileAttributes.ReadOnly in the project -> ReadOnly, Reason "The file is read-only on disk."
[Fact] public void Unsafe_paths_are_refused()                  // @"\\host\share\a.swift" -> Refused
[Fact] public void Path_spellings_give_one_key()               // Key("C:/P/a.swift") == Key(@"c:\p\.\A.swift")
[Fact] public void Sibling_folder_with_a_common_prefix_is_outside() // root C:\x\App, file C:\x\AppTests\a.swift -> ReadOnly
```

- [ ] **Step 2: Run to verify they fail.** Expected: `EditorPolicy` not defined.
- [ ] **Step 3: Implement.** `Key` = `Path.GetFullPath(path).ToUpperInvariant()`. Containment compares `GetFullPath(root)` plus a trailing separator, ignoring case. `.build` and `xtool` are tested as the first path segment under the root. The size, binary and encoding refusals belong to Task 1's `TryRead`, not here.
- [ ] **Step 4: Run to verify they pass.** Expected: 7 passed.
- [ ] **Step 5: Commit**: `git commit -m "Decide how the built-in editor opens a file"` (with both files).

### Task 3: Markers from issues and test failures

**Files:**
- Create: `IosDevSetup/Services/Editor/EditorMarkers.cs`
- Test: `IosDevSetup.Tests/EditorMarkersTests.cs`

**Interfaces:**
- Consumes: `Issue` (`Severity`, `File`, `Line`, `Column`, `Message`, `Notes`), `TestFailure` (`File`, `Line`, `Column`, `Message`, `Details`), `EditorPolicy.Key`.
- Produces: `public sealed record EditorMarker(int Severity, int Line, int Column, int EndColumn, string Message)` (Monaco `MarkerSeverity`: 8 error, 4 warning; `EndColumn` 0 means the end of the line) and `public static class EditorMarkers` with `public const int MaxPerFile = 300;` and `public static IReadOnlyList<EditorMarker> For(string file, IEnumerable<Issue> issues, IEnumerable<TestFailure> failures)`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Errors_and_warnings_of_the_file_become_markers()
// error at 16:43 -> (8, 16, 43, 0, msg); warning -> Severity 4; an issue in another file -> absent; File spelled "c:/P/A.swift" still matches
[Fact] public void Missing_line_or_column_points_at_the_start()   // Line 0 -> 1, Column 0 -> 1
[Fact] public void Notes_and_details_join_the_message()           // Notes ["note: x"] -> Message "msg\nnote: x"; failure Details ["a","b"] -> "msg\na\nb"
[Fact] public void Failed_expectations_are_errors()               // TestFailure at line 32 -> Severity 8, Line 32
[Fact] public void At_most_300_markers_per_file()                 // 400 issues -> 300, errors first
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement** with errors ordered before warnings, then by line.
- [ ] **Step 4: Run to verify they pass.** Expected: 5 passed.
- [ ] **Step 5: Commit**: `git commit -m "Turn build issues and test failures into editor markers"`.

### Task 4: App shortcuts the editor must pass on

**Files:**
- Modify: `IosDevSetup/Services/Parsing/KeyChord.cs` (`KeyChord`, `Keybindings.Defaults`, `Keybindings`)
- Test: `IosDevSetup.Tests/EditorKeysTests.cs`

**Interfaces:**
- Consumes: `Keybindings.Create(string? userJson)`, `Keybindings.Bindings`.
- Produces: `public sealed record DomChord(string? Key, string? Code, bool Ctrl, bool Shift, bool Alt)`, `public DomChord? KeyChord.ToDom()` (null for keys it can't express), and `public IReadOnlyList<(DomChord Chord, string Command)> Keybindings.ForEditor()`. New defaults in `Keybindings.Defaults`: `("Ctrl+S", "save")`, `("Ctrl+Shift+S", "save-all")`, `("Ctrl+W", "close-tab")`, `("Alt+Shift+O", "open-external")`, `("Ctrl+5", "view:code")`, `("F6", "focus-next-area")`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Letters_match_the_typed_character_digits_the_key()
// Ctrl+Shift+P -> Key "p", Code null, Ctrl, Shift; Ctrl+1 -> Key null, Code "Digit1"
[Fact] public void Function_and_named_keys_use_their_names()   // F5 -> Key "F5"; Shift+F8 -> Key "F8", Shift; Ctrl+. -> Key "."
[Fact] public void Editor_table_has_the_app_commands()         // ForEditor() of Create(null) contains (Key "b", Ctrl) -> "build" and (Key "F5") -> "run"; "save" is absent (the page saves itself)
[Fact] public void User_bindings_reach_the_editor()            // Create("[{\"key\":\"ctrl+alt+k\",\"command\":\"build\"}]").ForEditor() contains (Key "k", Ctrl, Alt) -> "build"
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.** A–Z become `Key` lowercase; 0–9 become `Code "Digit<n>"`; F1–F24, arrows, Home, End, PageUp, PageDown, Delete, Escape, Enter and Tab become `Key` with their DOM names; `,` `.` `/` `;` become `Key` with the character; anything else gives null. `ForEditor` skips `save`, which the page handles itself and posts as a `save` message.
- [ ] **Step 4: Run to verify they pass.** Run the whole suite too: existing keybinding tests in `ShellParsingTests` must still pass.
- [ ] **Step 5: Commit**: `git commit -m "Express app shortcuts for the editor page"`.

### Task 5: The message protocol

**Files:**
- Create: `IosDevSetup/Services/Editor/EditorProtocol.cs`
- Test: `IosDevSetup.Tests/EditorProtocolTests.cs`

**Interfaces:**
- Consumes: `DomChord`, `EditorMarker`.
- Produces:
  - Host to page, each returning a JSON string: `Init(string theme, int fontSize, IReadOnlyList<(DomChord Chord, string Command)> keys)`, `Open(string id, string text, string language, bool readOnly, int line, int column)`, `Show(string id, int line, int column)`, `Close(string id)`, `Reload(string id, string text)`, `Saved(string id)`, `Markers(string id, IReadOnlyList<EditorMarker> markers)`, `Theme(string theme)`, `FontSize(int size)`, `Compare(string id, string diskText)`, `RequestTexts(int requestId, IReadOnlyList<string> ids)`. Themes are `"vs"` and `"vs-dark"`.
  - Page to host: `public abstract record EditorEvent` with `Ready`, `Changed(string Id, bool Dirty)`, `Save(string Id, string Text)`, `Texts(int RequestId, IReadOnlyDictionary<string, string> ById)`, `Key(string Command)`, `Cursor(string Id, int Line, int Column)`, `FontSizeChanged(int Size)`, `CompareClosed(string Id)`, parsed by `public static EditorEvent? Parse(string json)`.
  - `public static string LanguageFor(string path)`.

  The wire format is `{"type":"<camelCase name>", ...camelCase fields}`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Open_escapes_any_text()          // text "</script>\"\n\u2028" survives Parse(JsonDocument) of Open(...) unchanged
[Fact] public void Init_lists_the_keys()            // Init("vs-dark", 14, [(new DomChord("b", null, true, false, false), "build")]) has keys[0].key "b", .ctrl true, .command "build"
[Fact] public void Page_messages_parse_into_events() // {"type":"save","id":"3","text":"x"} -> Save("3","x"); texts, key, cursor, changed, fontSizeChanged, ready, compareClosed likewise
[Fact] public void Bad_messages_are_ignored()       // "", "[]", "{}", {"type":"save"} (no id), {"type":"eval","js":"1"}, {"type":"cursor","id":"1","line":"x"} -> null
[Fact] public void Languages_follow_the_extension() // .swift swift; .yml/.yaml yaml; .plist/.entitlements/.xml xml; .md markdown; .json json; .sh shell; .txt plaintext
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement** with `Utf8JsonWriter` and `JsonDocument` (no serializer reflection). Reject strings over 8 MB.
- [ ] **Step 4: Run to verify they pass.**
- [ ] **Step 5: Commit**: `git commit -m "Define the messages between the app and the editor page"`.

### Task 6: Monaco in the exe, and the editor page

**Files:**
- Modify: `IosDevSetup/IosDevSetup.csproj`
- Create: `IosDevSetup/Editor/editor.html`, `IosDevSetup/Editor/editor.js`, `IosDevSetup/Editor/editor.css`, `IosDevSetup/Services/Editor/EditorAssets.cs`
- Test: `IosDevSetup.Tests/EditorAssetsTests.cs`

**Interfaces:**
- Consumes: `AppSettings.DataDir`, the protocol of Task 5 (the page implements its other half).
- Produces: `public static class EditorAssets` with `public const string MonacoVersion = "0.58.0";`, `public static string EnsureExtracted()` (returns the folder holding `editor.html`, `editor.js`, `editor.css` and `monaco/vs/...`), and the seam `internal static string EnsureExtracted(string root, Func<string, Stream?> resource, string stamp)`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Extracts_the_page_and_monaco()        // resources: "monaco.zip" (in-memory zip with vs/loader.js), "editor/editor.html" -> folder <root>\<stamp> has editor.html and monaco\vs\loader.js and ".complete"
[Fact] public void Second_call_reuses_the_folder()        // second call with the same stamp doesn't open any resource
[Fact] public void Unfinished_extraction_is_redone()      // folder without ".complete" -> extracted again
[Fact] public void Older_stamps_are_removed()            // <root>\old exists -> deleted after extracting <root>\new
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement `EditorAssets`.** Extract into `<stamp>.tmp`, write `.complete`, then `Directory.Move` to `<stamp>`. The root is `Path.Combine(AppSettings.DataDir, "editor")`. The stamp is `MonacoVersion + "-" + the first 8 hex digits of the assembly's ModuleVersionId`, so a new build ships its page.
- [ ] **Step 4: Add the build target to the csproj.** Properties `MonacoVersion` `0.58.0` and `MonacoIntegrity` (the value in Global Constraints). Add a target `FetchMonaco` with `BeforeTargets="PrepareForBuild"`, skipped when `$(IntermediateOutputPath)monaco\$(MonacoVersion)\monaco.zip` exists. It does `DownloadFile` from `https://registry.npmjs.org/monaco-editor/-/monaco-editor-$(MonacoVersion).tgz`, then `GetFileHash` (Algorithm `SHA512`, HashEncoding `base64`), then an `Error` unless `sha512-<hash>` equals `$(MonacoIntegrity)`. It then runs `Exec tar -xzf` into a scratch folder, copies `LICENSE` and `ThirdPartyNotices.txt` into `package/min`, and runs `ZipDirectory` on `package/min` to `monaco.zip`. Add `EmbeddedResource` items: `monaco.zip` with LogicalName `monaco.zip`, and `Editor\*.*` with LogicalName `editor/%(Filename)%(Extension)`.
- [ ] **Step 5: Write the page.**
  - `editor.html`: a CSP meta tag `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self' data:; img-src 'self' data:; worker-src 'self' blob:; connect-src 'self'`. It loads `monaco/vs/loader.js`, `editor.css` and `editor.js`, and holds a container plus a hidden compare overlay with a Close button.
  - `editor.js` sets the loader path `{ vs: 'monaco/vs' }`, `require(['vs/editor/editor.main'])`, and creates one editor with `automaticLayout`, `minimap: {enabled: false}`, `links: false`, `accessibilitySupport: 'auto'` and font `'Cascadia Mono', Consolas, monospace`. It keeps one model per id with its saved alternative version id and its view state.
  - It handles every host message of Task 5 and posts every page event of Task 5. `changed` goes only when dirty flips. Ctrl+S posts `save`; Ctrl+= / Ctrl+- / Ctrl+0 zoom and post `fontSizeChanged`. A capture-phase `keydown` on `window` matches the `init` keys (letters by `event.key.toLowerCase()`, digits by `event.code`), then calls `preventDefault` and `stopPropagation` and posts `key`. Markers go to `monaco.editor.setModelMarkers(model, 'build', ...)`, with `EndColumn` 0 meaning `model.getLineMaxColumn(line)`. `compare` shows `monaco.editor.createDiffEditor`, read-only, in the overlay. `ready` is posted after `init` is applied.
- [ ] **Step 6: Build and check.** Run `dotnet build -c Debug`. Expected: 0 errors, `obj\...\monaco\0.58.0\monaco.zip` about 4.1 MB, and a second build skips the download. Corrupt one byte of `MonacoIntegrity` once to see the `Error`, then restore it.
- [ ] **Step 7: Run the tests.** Expected: 4 passed, plus the whole suite.
- [ ] **Step 8: Commit**: `git commit -m "Ship Monaco and the editor page inside the app"`.

### Task 7: The Code view opens files

**Files:**
- Create: `IosDevSetup/Services/Editor/EditorBridge.cs`, `IosDevSetup/Services/Editor/EditorDocument.cs`, `IosDevSetup/Controls/EditorView.xaml`, `IosDevSetup/Controls/EditorView.xaml.cs`
- Modify: `IosDevSetup/MainWindow.xaml` (a nav item `Content="Code"`, `Tag="code"`, after Environment, with a code glyph), `IosDevSetup/MainWindow.xaml.cs` (`Nav_SelectionChanged` maps `"code"` to the view; the command list gains `view:code`), `IosDevSetup/Services/EditorLauncher.cs`, `IosDevSetup/Services/AppSettings.cs`, `IosDevSetup/Pages/SettingsPage.xaml` and `.xaml.cs`, `IosDevSetup/Services/CommandServer.cs`

**Interfaces:**
- Consumes: Tasks 1, 2, 5 and 6.
- Produces:
  - `public sealed class EditorBridge` with `public EditorBridge(WebView2 view)`, `public Task<bool> StartAsync(string assetsFolder, string userDataFolder)` (false when the WebView2 runtime is missing), `public void Post(string json)`, `public event EventHandler<EditorEvent>? Received`, `public bool IsReady { get; }`, and, in DEBUG only, `public Task<string> EvalAsync(string script)`.
  - `public sealed class EditorDocument` with `Id`, `Path`, `Key`, `Format` (TextFileFormat), `IsReadOnly`, `ReadOnlyReason`, `IsDirty`, `StampTime`, `StampLength`, `Line`, `Column`, `ConflictOnDisk`, `DeletedOnDisk`.
  - `EditorView` with `public bool TryOpen(string path, int line, int column)` (decides synchronously with `EditorPolicy` and `TextFile.TryRead`; false means "use the external editor"; on true it shows the tab, starting the bridge on first use), `public EditorDocument? Current { get; }`, `public event EventHandler<string>? CommandRequested`, `public event EventHandler? DocumentsChanged`, and `public event EventHandler<(string Title, string Message)>? Notice`.
  - In `EditorLauncher`: `public static Func<string, int, int, bool>? InApp { get; set; }` and `public static bool OpenExternal(string file, int line = 0, int column = 0)` (today's `OpenFile` body). `OpenFile` tries `InApp` first when `Settings.OpenFilesIn == "builtin"`.
  - `AppSettings.OpenFilesIn` defaults to `"builtin"` (the other value is `"external"`).
  - `MainWindow` holds the view as `private readonly EditorView _code = new();` (later tasks use `_code`), and the view's `public bool RuntimeMissing { get; }`.

- [ ] **Step 1: `EditorBridge`.** Create the environment with `CoreWebView2Environment.CreateWithOptionsAsync(null, Path.Combine(AppSettings.DataDir, "editor", "webview"), null)`, then `EnsureCoreWebView2Async(env)`, mapping `editor.iosdevsetup.local` to the assets folder with `CoreWebView2HostResourceAccessKind.Deny`. Apply every lockdown setting in Global Constraints. `NavigationStarting` cancels other URIs; `NewWindowRequested.Handled = true`; `DownloadStarting.Cancel = true`; `PermissionRequested` denies. `WebMessageReceived` checks `Source` against the origin, then calls `EditorProtocol.Parse`. A runtime-missing exception (`WebView2RuntimeNotFoundException` or `COMException` from environment creation) returns false.
- [ ] **Step 2: `EditorView`.** A `TabView` (close buttons, no add button) over an `InfoBar` (read-only reason, later conflicts) and the `WebView2`. One tab per `EditorPolicy.Key`: opening an open file selects it and posts `Show`. The tab header is the file name; its tooltip is `ScreenshotMode.Text(path)`. Selecting a tab posts `Show`. Closing a clean tab posts `Close`.
- [ ] **Step 3: Routing.** `MainWindow` sets `EditorLauncher.InApp = (f, l, c) => { if (!_code.TryOpen(f, l, c)) return false; Navigate("code"); return true; };`. Settings' VS Code card gets an "Open files in" ComboBox (`OpenFilesInBox`: "Built-in editor" tag `builtin`, "VS Code / the editor set below" tag `external`). When `StartAsync` returns false, the view sets `RuntimeMissing` and raises `Notice` ("The built-in editor needs the WebView2 runtime", "Files open in your editor instead."). Every later `TryOpen` returns false, and Settings shows that sentence under `OpenFilesInBox` while `RuntimeMissing` is true.
- [ ] **Step 4: Test hook (DEBUG only).** In `CommandServer`, under `#if DEBUG`, add a case `editor-eval` when `IOSDEVSETUP_EDITOR_TEST=1`. It runs `EvalAsync(parts[1])` on the UI thread and sends the result as an `L` line, then `E 0`. Later tasks' checks type into Monaco through it, for example `monaco.editor.getEditors()[0].trigger('t','type',{text:'x'})`, without taking the user's focus.
- [ ] **Step 5: Build and check in a test copy.** Use `IOSDEVSETUP_DATA=<scratch>`, `IOSDEVSETUP_NO_BRIDGE=1` and `IOSDEVSETUP_EDITOR_TEST=1`, on a scratch Swift package with an error. Expected:
  - double-clicking the issue (UIA) shows the Code view with the file at the error line (screenshot);
  - a second open of the same file keeps one tab;
  - a file under `.build` shows the read-only bar;
  - a binary file in the explorer opens externally;
  - `editor-eval "document.title"` answers.
- [ ] **Step 6: Run the whole test suite.** Expected: all passed.
- [ ] **Step 7: Commit**: `git commit -m "Open files in a built-in editor view"`.

### Task 8: Editing, saving and never losing changes

**Files:**
- Create: `IosDevSetup/Services/Editor/PendingRequests.cs`
- Test: `IosDevSetup.Tests/PendingRequestsTests.cs`
- Modify: `IosDevSetup/Controls/EditorView.xaml.cs`, `IosDevSetup/MainWindow.xaml.cs` (File menu "Save" and "Save all", commands `save`, `save-all`, `close-tab`; `RunCommandCoreAsync`; `AppWindow.Closing`; the `close-project` case; `OpenProjectAsync`), `IosDevSetup/Services/AppSettings.cs` (`ProjectPrefs.OpenFiles`)

**Interfaces:**
- Consumes: Tasks 1, 5 and 7.
- Produces:
  - `public sealed class PendingRequests` with `public (int Id, Task<IReadOnlyDictionary<string, string>?> Result) Start(TimeSpan timeout)` and `public void Complete(int id, IReadOnlyDictionary<string, string> texts)`.
  - On `EditorView`: `public bool HasUnsaved { get; }`, `public Task<bool> SaveAsync(EditorDocument doc)` (false keeps it dirty and raises `Notice`), `public Task<bool> SaveAllAsync()` (true when nothing is left unsaved), `public Task<bool> CloseTabAsync(EditorDocument doc)`, `public Task<bool> CloseAllAsync()` (prompts; false means cancelled), `public IReadOnlyList<OpenFileState> TabState()`, `public void Restore(IReadOnlyList<OpenFileState> tabs)`.
  - `public sealed class OpenFileState { public string Path { get; set; } = ""; public int Line { get; set; } public int Column { get; set; } }`, and `ProjectPrefs.OpenFiles` as `List<OpenFileState>`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Texts_request_completes_or_times_out()
// Start(1 s) then Complete(id, {"1":"a"}) -> result {"1":"a"}; Start(50 ms) without Complete -> null
[Fact] public void Unknown_or_repeated_completions_are_ignored()
// Complete(999, ...) doesn't throw; completing the same id twice keeps the first
```

- [ ] **Step 2: Run to verify they fail.** Then **Step 3: implement `PendingRequests`**, and **Step 4: run to verify they pass.**
- [ ] **Step 5: Saving.**
  - A page `save` calls `TextFile.Save` with the document's format, updates its stamp, posts `Saved`, and clears `IsDirty`.
  - `SaveAllAsync` asks the page for the dirty ids with `RequestTexts` (5 s timeout), saves each, and returns false if any failed or timed out.
  - `Changed` updates `IsDirty`: the tab header gets a `•` and `DocumentsChanged` is raised.
  - The `save` command saves `Current`; `save-all` calls `SaveAllAsync`.
  - A successful save is announced to screen readers: `FrameworkElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(...)` with "Saved <file name>".
- [ ] **Step 6: Save before commands.** At the top of `RunCommandCoreAsync`, for `run`, `build`, `ipa` and `test`: `if (!await _code.SaveAllAsync()) { ShowNotice(Warning, "Not saved", "Fix the save problem, then try again.", null); return; }`. The Build-on-save setting applies to page saves of `.swift` files.
- [ ] **Step 7: Prompts.** A `ContentDialog` "Save changes to N files?" with Save, Don't save and Cancel is used by `CloseTabAsync`, `CloseAllAsync`, `close-project` and opening another project. On window close, `AppWindow.Closing` sets `Cancel` while `HasUnsaved`, prompts, then closes again when allowed. "Don't save" discards and closes the tabs.
- [ ] **Step 8: Restore.** Save `TabState()` to `Settings.For(project).OpenFiles` when tabs change. Call `Restore` after a project opens: tabs are created lazily, and the page loads them on first show. Paths that no longer pass `EditorPolicy` are dropped.
- [ ] **Step 9: Check in the test copy.** Expected:
  - type through `editor-eval`, then the tab shows `•`;
  - Ctrl+S (`editor-eval` dispatching a KeyboardEvent) writes the file with CRLF kept;
  - Ctrl+B right after an edit compiles the new text: an inserted syntax error appears in Issues;
  - closing the window with a dirty tab shows the dialog, and Cancel keeps the window;
  - restarting restores the tabs.
- [ ] **Step 10: Commit**: `git commit -m "Save edits and ask before losing them"`.

### Task 9: Changes made on disk

**Files:**
- Create: `IosDevSetup/Services/Editor/DiskWatcher.cs`
- Modify: `IosDevSetup/Services/Editor/EditorDocument.cs`, `IosDevSetup/Controls/EditorView.xaml.cs`
- Test: `IosDevSetup.Tests/EditorDocumentTests.cs`

**Interfaces:**
- Produces:
  - `public enum DiskState { Unchanged, Changed, Deleted }` and `public static DiskState EditorDocument.Check(EditorDocument doc, (DateTime LastWriteUtc, long Length)? stamp)`.
  - `public bool EditorDocument.CanSave` (false while `ConflictOnDisk`) and `public void EditorDocument.KeepMine()`.
  - `public sealed class DiskWatcher : IDisposable` with `public DiskWatcher(string root, Action<IReadOnlyCollection<string>> changed)` (debounced 300 ms, on the UI thread through the caller's dispatcher).

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Same_stamp_is_unchanged_other_stamp_is_changed_missing_is_deleted()
[Fact] public void Our_own_save_is_not_a_change()     // after TextFile.Save + stamp update -> Unchanged
[Fact] public void Save_is_refused_after_a_conflict_until_keep_mine()
// dirty doc + Changed -> ConflictOnDisk true, CanSave false; KeepMine() -> CanSave true, ConflictOnDisk false
```

- [ ] **Step 2: Run to verify they fail.** **Step 3: implement.** **Step 4: run to verify they pass.**
- [ ] **Step 5: React in the view.** Changes are checked from the watcher for project files, and for all open documents on window activation.
  - **Clean tab, changed on disk:** reload with `Reload`, keeping the view state.
  - **Dirty tab, changed on disk:** set `ConflictOnDisk` and show the bar "Changed on disk" with three buttons:
    - Reload discards your edits and reloads.
    - Keep mine calls `KeepMine()`; the next save overwrites.
    - Compare posts `Compare` with the disk text.
  - **Deleted on disk:** set `DeletedOnDisk` and show the bar "Deleted on disk. Save puts it back."
  - **Save while `!CanSave`:** raises `Notice` and does nothing.
- [ ] **Step 6: Check in the test copy.** Expected:
  - edit a file with PowerShell `Set-Content` while the tab is clean: it reloads;
  - make the tab dirty, change the file on disk: the bar shows, Ctrl+S is refused, Compare shows both, Keep mine then Ctrl+S overwrites;
  - delete the file: the bar shows, and Save recreates it.
- [ ] **Step 7: Commit**: `git commit -m "Follow changes made to open files on disk"`.

### Task 10: Squiggles and issue navigation

**Files:**
- Modify: `IosDevSetup/Controls/EditorView.xaml.cs` (`public void SetProblems(IReadOnlyList<Issue> issues, IReadOnlyList<TestFailure> failures)`: keeps them and posts `Markers` for every open document, and for each document opened later), `IosDevSetup/Controls/TestsView.xaml.cs` (`public IReadOnlyList<TestFailure> Failures()`: all failures of the last run), `IosDevSetup/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `EditorMarkers.For` (Task 3), `IssueParser.Snapshot()`, `Build.Finished`, `TestsPanel.SummaryChanged`.

- [ ] **Step 1: Wire it.** On `Build.Finished`, `TestsPanel.SummaryChanged` and `close-project`, call `_code.SetProblems(Build.Issues.Snapshot(), TestsPanel.Failures())`. `GoToIssue` already goes through `EditorLauncher.OpenFile`, which now selects the tab and posts `Show` with the issue's line and column.
- [ ] **Step 2: Check in the test copy.** Expected:
  - after a failed build, the open file shows a red squiggle at 16:43 whose hover is the compiler message;
  - F8 and Shift+F8 move between issues in the Issues panel and the editor together;
  - a failing test shows a squiggle at its `#expect` line;
  - a passing rebuild clears them.
- [ ] **Step 3: Run the whole test suite, then commit**: `git commit -m "Show build and test problems in the editor"`.

### Task 11: Shortcuts, look and hand-off to VS Code

**Files:**
- Modify: `IosDevSetup/Controls/EditorView.xaml(.cs)` (an "Open in VS Code" button in the tab strip footer), `IosDevSetup/MainWindow.xaml.cs` (handle `CommandRequested`, `open-external`, `close-tab`, `focus-next-area`; theme and font changes; re-send keys when `keybindings.json` reloads), `IosDevSetup/Services/AppSettings.cs` (`EditorFontSize`, default 14), `IosDevSetup/Pages/SettingsPage.xaml(.cs)` (an "Editor font size" NumberBox, 8–32, in the Appearance card)

**Interfaces:**
- Consumes: `Keybindings.ForEditor()` (Task 4), `EditorProtocol.Init/Theme/FontSize` (Task 5), `EditorLauncher.OpenExternal` (Task 7), `SaveAsync` (Task 8).

- [ ] **Step 1: Keys.** `Init` sends `_keys.ForEditor()`. A `Key` event raises `CommandRequested(command)`, which `MainWindow` runs through `RunCommandAsync`. `focus-next-area` moves focus from the editor to the explorer, to the panel, then back to the editor.
- [ ] **Step 2: Look.** The theme follows the app's (`vs` or `vs-dark`, also live when changed in Settings or by the system). The font size comes from `EditorFontSize`; `FontSizeChanged` from zooming saves it. Compact mode uses `TabViewWidthMode.Compact`.
- [ ] **Step 3: Hand-off.** "Open in VS Code" and `open-external` save the current document when it is dirty, then call `EditorLauncher.OpenExternal(path, line, column)` with the last `Cursor` position.
- [ ] **Step 4: Check in the test copy.** Expected:
  - F5, Ctrl+B, Ctrl+Shift+P and F8 dispatched into the page run the app's commands, including with a French layout (`event.key` "p", `event.code` "KeyP" or "KeyA");
  - switching to the light theme repaints the editor;
  - Ctrl+= grows the text, and the size survives a restart;
  - Alt+Shift+O opens VS Code at the line;
  - with `IOSDEVSETUP_SCREENSHOTS=1`, tab tooltips show `C:\Users\you`.
- [ ] **Step 5: Commit**: `git commit -m "Pass app shortcuts through the editor and match the app's look"`.

### Task 12: Docs, size check and the whole flow

**Files:**
- Modify: `README.md` (a "Quick edit" feature bullet, Monaco in Credits with its MIT license, the Limitations line on completion), `docs/how-it-works.md` (a "Built-in editor" section: assets, bridge lockdown, protocol, saving), `docs/design/2026-12-10-quick-edit.md` (the design says Monaco's own palette is on F1, but the app already binds F1 to its palette, so Monaco's palette isn't used: update that line)
- Create: `docs/images/quick-edit.png` (screenshot mode, the sample project with an error)

- [ ] **Step 1: Release publish** with the repo's publish command into `out\ide2`. Expected: it publishes with no trimming warnings about WebView2, the exe is at most 5 MB larger than the 0e30cea-era 36.8 MB, and the published exe opens a file in the Code view (trimming didn't remove the WebView2 projections).
- [ ] **Step 2: The flow, once, in the published copy.** Build fails, then: double-click the error, fix the line, Ctrl+B, the build succeeds. Measure the first open: Code view visible with text in under 1.5 s. Check memory with the editor open (Task Manager working set of the app plus its msedgewebview2 processes): about 150 MB more at most.
- [ ] **Step 3: Write the docs and take the screenshot**, scan the diff for personal data, and commit: `git commit -m "Document quick edit"`.
