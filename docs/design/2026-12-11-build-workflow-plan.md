# Building the exe on GitHub: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A manual GitHub Actions workflow that tests and builds `iOSDevSetup.exe` and, given a version, publishes it as a GitHub Release.

**Architecture:** One workflow file, `.github/workflows/build.yml`, with a `build` job (Windows, read-only) and a `release` job (Linux, writes contents, only with a version). The README says how to run it.

**Tech Stack:** GitHub Actions, PowerShell 7 (Windows runner), bash + `gh` (Linux runner), .NET 10 SDK.

**Spec:** docs/design/2026-12-11-build-workflow.md

## Global Constraints

- Trigger: `workflow_dispatch` only; input `version` (string, optional, default empty).
- Top-level `permissions: {}`; `build`: `contents: read`; `release`: `contents: write`.
- Actions, pinned by SHA:
  - `actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1` (v7.0.1), with `persist-credentials: false`
  - `actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73` (v6.1.0), with `global-json-file: global.json`
  - `actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9` (v7.0.2), with `if-no-files-found: error`, `retention-days: 30`
  - `actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333` (v8.0.2)
- No `${{ inputs.* }}` or `${{ github.event.* }}` inside any `run:` script: values come in through `env:`.
- Version: `^\d{1,5}\.\d{1,5}\.\d{1,5}$`, each part ≤ 65534; the tag `v<version>` must not exist yet.
- Commands, as in the README: `dotnet test windows/IosDevSetup.Tests -nologo`, then
  `dotnet publish windows/IosDevSetup/IosDevSetup.csproj -c Release -o out/publish`, plus `-p:Version=<version>` when given.
- Files: `out/publish/iOSDevSetup.exe` and `out/publish/iOSDevSetup.exe.sha256` (`<lowercase hex>  iOSDevSetup.exe`, one line, LF, the format `sha256sum -c` reads).
- Artifact name: `iOSDevSetup-<version>`, or `iOSDevSetup-build<run number>` without a version.
- Release: tag `v<version>` at the built commit (`GITHUB_SHA`), title `iOS Dev Setup <version>`, generated notes, the two files.

## Review Focus

- A version like `1.2`, `v1.2.0`, `1.2.0 ` or `1.2.0; echo hi`: refused before building; nothing is published, nothing runs.
- A version whose tag already exists: refused before building (no release replaced, none on another commit).
- A fresh runner without the Monaco and xterm.js downloads cached in `obj`: they're fetched and pass their hash checks.
- A runner .NET SDK newer than `global.json`'s 10.0.116: `rollForward: latestFeature` accepts it.
- The publish folder holding more than the exe: only the exe and its checksum are uploaded and released.

---

### Task 1: The workflow and its README section

This is a configuration file with no test harness of its own. The checks below stand in for its tests: a
structure check written first (it fails while the file is missing), then the workflow's own commands run
in a fresh clone.

**Files:**
- Create: `.github/workflows/build.yml`
- Modify: `README.md` ("Building from source": a paragraph "On GitHub" after the `dotnet publish` block)
- Scratch (not committed): `<scratchpad>/check-workflow.py`

- [ ] **Step 1: Write the structure check** — Python + PyYAML, reads `.github/workflows/build.yml` and asserts:
  the triggers are exactly `{workflow_dispatch}` with input `version` (`required: false`); top-level
  `permissions == {}`; `build.permissions == {contents: read}` on `windows-latest`;
  `release.permissions == {contents: write}`, `needs: build`, `if` tests `inputs.version != ''`; every `uses:`
  matches `actions/<name>@<40 hex>` and is one of the four SHAs above; no `run:` contains `${{ inputs` or
  `${{ github.event`; checkout has `persist-credentials: false`.
- [ ] **Step 2: Run it** — `python <scratchpad>/check-workflow.py` → Expected: fails, file not found.
- [ ] **Step 3: Write `.github/workflows/build.yml`** per the Global Constraints. The `build` job, in order:
  checkout; check the version (pwsh: format, part limit, and the tag lookup
  `gh api repos/$env:GITHUB_REPOSITORY/git/ref/tags/v$env:VERSION`, which must fail with 404; `GH_TOKEN` from
  `github.token`); setup-dotnet; test; publish; write the checksum; upload. The `release` job: download into
  `dist`, then `gh release create`.
- [ ] **Step 4: Run the structure check** → Expected: `ok`.
- [ ] **Step 5: Run the version check script locally** with `VERSION` set to `1.2.0`, empty, `1.2`, `v1.2.0`, `70000.0.0`,
  `1.2.0; echo hi` (tag lookup skipped locally: no token) → Expected: the first two pass, the rest fail with the reason.
- [ ] **Step 6: Run the build job's commands in a fresh clone** of this branch in the scratchpad (no `obj` cache),
  with `-p:Version=9.9.9` → Expected: tests pass; `out/publish` holds `iOSDevSetup.exe`; its file version is
  `9.9.9`; `iOSDevSetup.exe.sha256` matches `Get-FileHash` and has LF and two spaces.
- [ ] **Step 7: README** — "On GitHub" paragraph: Actions > Build > Run workflow; empty version gives a download on
  the run page; a version publishes the release `v<version>`; the exe isn't signed (SmartScreen).
- [ ] **Step 8: Commit** — `git add .github/workflows/build.yml README.md && git commit -m "Build workflow: manual exe build and release on GitHub"`.

The first real run happens on GitHub after a push, which waits for the user's approval and a personal-data scan.
