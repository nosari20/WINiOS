# Managed configuration on Run: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Project > Run gets a plist file that every launch from the app passes as `-com.apple.configuration.managed`, so the app reads it as if an MDM had pushed it.

**Architecture:** A pure helper (`Services/Parsing/ManagedConfig.cs`, unit tested) turns the file into a one-line XML argument. `Actions.LaunchOptions` adds it for every launch; `BuildService` checks it before building on Run. `launch-app.sh` quotes with Python's `shlex.quote` so pymobiledevice3's `shlex.split` gets every argument back intact.

**Tech Stack:** C# / .NET 10, WinUI 3, xUnit, bash + Python 3 in WSL.

**Spec:** docs/design/2026-12-11-managed-config.md

## Global Constraints

- Argument name exactly `-com.apple.configuration.managed`; value is XML (`<plist version="1.0"><dict>…</dict></plist>` on one line).
- Line breaks, carriage returns and tabs inside values become `&#10;`, `&#13;`, `&#9;`; `&`, `<`, `>` escaped; nothing else changes in text.
- Allowed elements: `plist dict array key string integer real true false date data`; anything else is a `FormatException`.
- Over 30,000 characters (the quoted argument) is a `FormatException`.
- Settings are per project (`ProjectPrefs`): `ManagedConfigPath` (string, default ""), `ManagedConfigOn` (bool, default true).
- The managed argument goes after `--env` options and before the user's launch arguments.

## Review Focus

- A plist with a comment containing an apostrophe (MDMContacts' own file): must still pass (comments dropped, quoting safe).
- A `<string>` holding only spaces, or several lines: kept exactly.
- A relative path that leaves the project folder (`..\shared\config.plist`) and an absolute path: both resolve.
- The file deleted or locked after it was chosen: Run stops with the path and the reason, not a crash.
- Switch off with a path set: nothing is passed and no error for a broken file.

---

### Task 1: `ManagedConfig` helper

**Files:**
- Create: `windows/IosDevSetup/Services/Parsing/ManagedConfig.cs`
- Test: `windows/IosDevSetup.Tests/ManagedConfigTests.cs`

**Interfaces:**
- Produces: `public static class ManagedConfig` (namespace `IosDevSetup.Services`):
  - `const string Key = "com.apple.configuration.managed"`
  - `const int MaxLength = 30_000`
  - `static string Compact(string xml)`: one-line XML or `FormatException`
  - `static string Argument(string xml)`: `-com.apple.configuration.managed '<compact>'` (bash single quotes, `'` as `'\''`); `FormatException` past `MaxLength`
  - `static string ResolvePath(string projectDir, string stored)`: absolute path
  - `static string StoredPath(string projectDir, string chosen)`: relative when inside `projectDir`, else absolute
  - `static IReadOnlyList<string> TopKeys(string xml)`: the top dictionary's keys, in order

- [ ] **Step 1: Write the failing tests**: `Compact_drops_comments_and_layout_and_keeps_types` (MDMContacts-like file with DOCTYPE and a comment holding `MDM's` → exact one-line string), `Compact_keeps_text_exactly` (`"  "`, `"a\nb\tc"` → `&#10;`, `&#9;`; `&amp;`), `Compact_refuses_non_plist_elements` (`<foo/>`), `Compact_refuses_non_dictionary_top`, `Argument_quotes_for_bash` (value with `'`), `Argument_refuses_too_long`, `ResolvePath_*` (relative, `..`, absolute), `StoredPath_*`, `TopKeys_lists_keys`.
- [ ] **Step 2: Run** `dotnet test windows/IosDevSetup.Tests --filter ManagedConfigTests`: expected compile failure (no `ManagedConfig`).
- [ ] **Step 3: Implement.** Validate with `Plist.Parse`, then walk the XDocument loaded with `PreserveWhitespace`, writing elements recursively and skipping comments and whitespace-only text directly under `plist`, `dict` and `array`.
- [ ] **Step 4: Run** the filter: all pass; then the full suite.
- [ ] **Step 5: Commit** `Managed configuration: one-line plist argument helper`.

### Task 2: Settings, launches and the Run check

**Files:**
- Modify: `windows/IosDevSetup/Services/AppSettings.cs` (`ProjectPrefs`)
- Modify: `windows/IosDevSetup/Services/Actions.cs` (`LaunchOptions`, `LaunchAppAsync`)
- Modify: `windows/IosDevSetup/Services/BuildService.cs` (`RunXtool`, before the pre-build script when `launch`)
- Test: `windows/IosDevSetup.Tests/AppSettingsTests.cs`

**Interfaces:**
- Consumes: Task 1's `ManagedConfig`.
- Produces: `ProjectPrefs.ManagedConfigPath`, `ProjectPrefs.ManagedConfigOn`; `Actions.ManagedConfigArgument(string projectPath)` → `string?` (null when off or no path; throws `FormatException` whose message names the file and the reason, IO errors included).

- [ ] **Step 1: Failing test** `Managed_config_is_on_by_default_and_saved` (new prefs: path "", on true; round trip of path + off).
- [ ] **Step 2: Run**: compile failure; **Step 3** add the properties; **Step 4** pass.
- [ ] **Step 5:** `LaunchOptions` adds `ManagedConfigArgument` after the `--env` parts; `LaunchAppAsync` returns the exception message as its problem; `LaunchWithConsoleAsync` lets it throw (the console view already shows exception messages). In `RunXtool`, when `launch`, call it before the pre-build script: on `FormatException`, `SetResult(Error, "Managed configuration can't be read", message, "view:project", "Project")` and return.
- [ ] **Step 6:** build the app (0 warnings), full suite green. **Commit** `Managed configuration: pass it on every launch, check it before Run`.

### Task 3: launch-app.sh keeps every argument intact

**Files:**
- Modify: `windows/IosDevSetup/Scripts/launch-app.sh` (the `launch+=" $(printf '%q' "$a")"` loop)
- Test: `windows/IosDevSetup.Tests/ScriptTests.cs`

- [ ] **Step 1: Failing test** `Launch_arguments_are_quoted_for_shlex`: the script contains `shlex.quote` and no `printf '%q'`.
- [ ] **Step 2: Run**: fails. **Step 3:** `launch=$(python3 -c 'import shlex, sys; print(" ".join(shlex.quote(a) for a in sys.argv[1:]))' "$bundle" "$@")`.
- [ ] **Step 4:** test passes; in WSL, round-trip `a 'b c' $'d\ne' $'f\tg' "h'i"` through the line and `python3 -c 'import shlex,sys; print(shlex.split(sys.argv[1]))'`: expected the same five strings.
- [ ] **Step 5: Commit** `launch-app.sh: quote launch arguments for shlex`.

### Task 4: Project > Run UI

**Files:**
- Modify: `windows/IosDevSetup/Pages/ProjectPage.xaml` (Run panel, after `EnvBox`)
- Modify: `windows/IosDevSetup/Pages/ProjectPage.xaml.cs` (load, save, Choose..., status line)

- [ ] **Step 1:** header "Managed app configuration (MDM)", `ManagedConfigBox` (path, `Field_Changed`), `Choose...` (file picker for `.plist`, stores `StoredPath`), `ToggleSwitch ManagedConfigSwitch` ("Pass it when the app is opened from here"), `ManagedConfigStatus` (TopKeys count and names, or the error in the critical brush), description naming the `UserDefaults` call.
- [ ] **Step 2:** load from and save to `ProjectPrefs` with the other Run fields; status updates on path change and on load.
- [ ] **Step 3:** build, run the app (a side copy), check the panel with MDMContacts: status lists its 4 keys; a broken path shows the reason. **Commit** `Project > Run: managed app configuration file`.

### Task 5: Docs and the check on a device

**Files:**
- Modify: `README.md` (feature line with launch arguments), `docs/how-it-works.md` (Opening the app)

- [ ] **Step 1:** document it: what it passes, typed like an MDM, only for launches from here, Run again for a new one.
- [ ] **Step 2:** on the iPad, with a throwaway probe that prints the managed dictionary with types: Run from the app with a plist file containing a multi-line string and a value with an apostrophe; expected the same types as an MDM and the text exact. Uninstall the probe.
- [ ] **Step 3: Commit** `Docs: managed app configuration on Run`.
