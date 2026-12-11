# Documentation for the CLI, the app and its code: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A complete `--help` and `docs/cli.md` an AI agent can drive the CLI from, a user guide for the window, a `CONTRIBUTING.md`, and tests that fail when they drift from the code.

**Architecture:** The help text moves into `CommandChannel.Usage` (pure, compiled by the tests); `CommandLine` prints it. A `DocsTests` class finds the repo root (the folder holding `IosDevSetup.slnx`) and checks the Markdown files against `CommandChannel` and `Keybindings.Defaults`.

**Tech Stack:** C# / .NET 10, xUnit, Markdown.

**Spec:** docs/design/2026-12-11-dev-docs.md

## Global Constraints

- Commands, exactly `CommandChannel.Commands`: `build run test stop ipa clean`. Options: `--project <folder>`, `--paths windows|wsl`, `--no-wait`. Exit codes: 0 succeeded, 1 failed, 2 not a project / bad arguments, 3 the app didn't start, 4 busy, 5 didn't run (the output says why).
- The call shown first for PowerShell is the piped one: `iOSDevSetup.exe build 2>&1 | Out-String`.
- Shortcuts are spelled as in `Keybindings.Defaults` (`Ctrl+Shift+P`, `F5`, ``Ctrl+` ``).
- Example output is copied from real runs, with paths and names replaced by placeholders (`C:\src\MyApp`, `MyApp`): no personal data (device names, UDIDs, Apple ID, team ID, `C:\Users\<name>`).
- New files: `docs/cli.md`, `docs/user-guide.md`, `CONTRIBUTING.md`, `windows/IosDevSetup.Tests/DocsTests.cs`.

## Review Focus

- An agent in PowerShell calling the exe plainly: the help's first lines and `cli.md`'s first section show the piped call.
- An agent starting a command while another runs: exit 4, explained as "wait, then run again" (`stop` excepted).
- `run` with no device connected, or not signed in: the exit code and line that come back, taken from a real run.
- A project path with spaces, or on the WSL share, passed with `--project`: quoting shown per shell and tested.
- An agent running inside WSL: calling the exe through interop with `--paths wsl`, output captured.

---

### Task 1: The CLI's help and `docs/cli.md`

**Files:** Modify `windows/IosDevSetup/Services/CommandChannel.cs`, `windows/IosDevSetup/Services/CommandLine.cs`; create `docs/cli.md`, `windows/IosDevSetup.Tests/DocsTests.cs`.

**Interfaces:** Produces `public const string CommandChannel.Usage`; `DocsTests.RepoFile(string relative)` (used by Tasks 2 and 3).

- [ ] **Step 1: Tests** in `DocsTests`:
  - `Help_names_every_command_option_and_exit_code`: `Usage` contains each command, `--project`, `--paths`, `--no-wait`, and a line per exit code 0 to 5 (`^\s+[0-5]\s`, multiline).
  - `Help_shows_the_call_that_captures_output_in_PowerShell`: contains `2>&1 | Out-String`.
  - `Cli_doc_has_a_row_for_every_command_and_exit_code`: `docs/cli.md` has a table row starting ``| `<command>` |`` for each command and `| <code> |` for 0 to 5.
- [ ] **Step 2: Run** `dotnet test windows/IosDevSetup.Tests --filter DocsTests` → Expected: compile error (`Usage` missing).
- [ ] **Step 3: `CommandChannel.Usage`**: usage lines; one line per command (what it does, when it returns); options; exit codes with what to do next; per shell: Git Bash plain, PowerShell piped, cmd not captured (use PowerShell or bash), WSL with `--paths wsl`; what needs a person (sign in, trust, Environment). `CommandLine.Usage()` prints it. Under 60 lines of at most 100 characters.
- [ ] **Step 4: Real runs** in a test copy (screenshot mode, its own data folder) with a scratch copy of a project, from Git Bash and from PowerShell (piped), output kept in the scratchpad: build with a compile error, build after fixing it, test, clean, `run` (device; the app is uninstalled after), `run` while another command runs (`--no-wait` first), a folder that isn't a project, a bad option, `--project` with spaces, and from WSL with `--paths wsl`. → Expected: exit codes as in the Global Constraints; the error line in `file:line:col: error: message` form.
- [ ] **Step 5: `docs/cli.md`**: per-shell call table first; commands table; options; output (the lines, the issue form, the result line at the end); exit codes table with what an agent should do; what needs a person; examples from Step 4; a block to paste into a project's `AGENTS.md` or `CLAUDE.md`.
- [ ] **Step 6: Run** the DocsTests filter → Expected: pass. Then the full suite → Expected: all pass.
- [ ] **Step 7: Commit** `CLI: full --help and docs/cli.md for agents and scripts`.

### Task 2: `docs/user-guide.md`

**Files:** create `docs/user-guide.md`; modify `windows/IosDevSetup.Tests/DocsTests.cs`.

- [ ] **Step 1: Tests**: `Guide_lists_every_built_in_shortcut` (each `Keybindings.Defaults` key appears as `` `<key>` `` in a row of the guide's "Keyboard shortcuts" table) and `Guide_lists_no_shortcut_that_isnt_built_in` (every backticked key in that table's first column is a default).
- [ ] **Step 2: Run** → Expected: fail (file missing).
- [ ] **Step 3: Write the guide** from `MainWindow.xaml`, the pages and controls: the window's areas, toolbar, explorer, each view (Project, Screen, Device, Environment, Code, Settings), each panel (Output, Issues, Tests, Device log, Console, Crashes, Monitor, Terminal), menus, palette, `keybindings.json`, settings; the existing images where they fit. Names checked against a running test copy (menu and button names by UI Automation).
- [ ] **Step 4: Run** → Expected: pass.
- [ ] **Step 5: Commit** `Docs: user guide for the window, with every shortcut`.

### Task 3: `CONTRIBUTING.md` and the README's links

**Files:** create `CONTRIBUTING.md`; modify `README.md`, `windows/IosDevSetup.Tests/DocsTests.cs`.

- [ ] **Step 1: Test** `Relative_links_in_the_docs_point_to_files`: in `README.md`, `CONTRIBUTING.md` and `docs/*.md` (not `docs/design`), every Markdown link that isn't `http(s):`, `mailto:` or `#…` names an existing file (anchor dropped).
- [ ] **Step 2: Run** → Expected: fail (`CONTRIBUTING.md` missing).
- [ ] **Step 3: Write** `CONTRIBUTING.md` (setup, build, test, code map, rules, adding a command / shortcut / setting, checking UI without a device: test copy with its own data folder and screenshot mode, releasing with the Build workflow); README: a "Documentation" section after "Getting started" linking the four documents; "Contributing" points to `CONTRIBUTING.md`.
- [ ] **Step 4: Run** the DocsTests filter, then the full suite → Expected: all pass.
- [ ] **Step 5: Commit** `Docs: CONTRIBUTING.md and README links`.
