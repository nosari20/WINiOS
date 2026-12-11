# Building the exe on GitHub (short design)

## Why

The README tells people to download `iOSDevSetup.exe` from the releases page, but the repository has
no workflow and no release: the exe only exists where someone built it with
`dotnet publish -c Release`. A workflow on GitHub builds it the same way on a clean Windows machine,
runs the tests first, and can publish it as a release.

## Goals

- Started by hand only: Actions > Build > Run workflow (the user's choice: no build on push, pull
  request or tag).
- One optional input, the version (`1.2.0`):
  - empty: build, test, and attach `iOSDevSetup.exe` and its SHA-256 checksum to the run, as a
    download kept 30 days;
  - given: the same with the exe stamped with that version (Settings and the About box show it),
    then a GitHub Release `v1.2.0` at the run's commit with the two files and generated notes.

## Non-goals

- Code signing: the exe stays unsigned, so SmartScreen warns the first time a downloaded copy is
  opened. A certificate costs money; it can come later.
- Automatic builds, winget, a hand-written changelog.

## Approaches

1. **Manual "Run workflow" with an optional version (picked).** The user decides when a build or a
   release happens.
2. *Build on every push and pull request, release on a `v` tag.* Proposed first; the user chose
   manual only.

## Decisions (my calls)

- Two jobs. `build` on `windows-latest` with read-only access; `release` on `ubuntu-latest` with write
  access to contents, only when a version is given, so only the step that publishes can write.
- The version must be three numbers, each 0 to 65534 (a Windows file version's limit), checked
  before anything is built. A version whose tag already exists stops there too: a release is never
  replaced or put on another commit.
- The version reaches scripts only through environment variables, never written into a script
  (GitHub's guidance against script injection).
- GitHub's own actions only, pinned to commit SHAs with the version in a comment: checkout v7.0.1,
  setup-dotnet v6.1.0, upload-artifact v7.0.2, download-artifact v8.0.2. The release uses the `gh`
  tool already on GitHub's machines.
- The .NET SDK comes from `global.json`, as on a developer's PC.
- Releases can be made from any branch picked in the Run workflow menu; the release points at the
  commit that was built.

## Left to the builder

Step names and the wording of messages.
