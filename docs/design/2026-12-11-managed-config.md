# Managed app configuration without an MDM (short design)

## Why

Apps for managed devices read the configuration an MDM pushes with
`UserDefaults.standard.dictionary(forKey: "com.apple.configuration.managed")`. Testing that today
means deploying through the MDM. iOS also reads `-key value` launch arguments into `UserDefaults`
(the argument domain), and a value that is an XML property list arrives typed: verified on an iPad
(iOS 27), the app gets the same NSNumber, Boolean, Date, array and dictionary values an MDM sends,
from a full plist file or a bare `<dict>`. The old-style `{key=value;}` form gives strings only.

So Run can pass a plist file as `-com.apple.configuration.managed '<xml>'` and the app reads it with
its real code, unchanged.

## Goals

- Project > Run: choose a plist file (the one you'd paste into the MDM, e.g.
  `Config/ManagedAppConfig.plist`) and a switch to pass it or not.
- Every launch from here (Run, Open app, Run with console) reads the file again, so editing the file
  and pressing Run is enough.
- A file that isn't an XML plist with a dictionary at the top stops Run before building, with the
  reason; the other launches fail with the same reason.

## Non-goals

- Simulating a configuration pushed while the app runs (`UserDefaults.didChangeNotification`): Run
  again instead.
- Managed app feedback (`com.apple.feedback.managed`), MDM tokens such as `{{mail}}`.
- Opening the app from the home screen: the argument only exists for launches from here.

## Approaches

1. **File in Project > Run, passed as a launch argument (picked).** The user keeps one plist for both
   the MDM and local runs; no change to the app.
2. *Typing the argument in Launch arguments.* Works today but needs the XML on one line with shell
   quoting; that is what this removes.
3. *A debug-only code path in the app that writes the dictionary into its own defaults.* Changes the
   app and doesn't test the real read path; MDMContacts already has one for the Simulator.

## Decisions

- **Passing it**: the file is parsed with the app's `Plist` (XML, top-level dictionary), then written
  back on one line: comments and the whitespace between elements dropped, text kept exactly, line
  breaks and tabs inside values written as character references (`&#10;`, `&#9;`). It goes before the
  user's own launch arguments (a hand-typed `-com.apple.configuration.managed` still wins).
  Elements other than plist value types (`dict array key string integer real true false date data`)
  are refused, since iOS would then pass the whole text as a string.
- **Size**: more than 30,000 characters on one line is refused with a message (Windows limits a
  command line to 32,767).
- **launch-app.sh** quotes the arguments it hands pymobiledevice3 with Python's `shlex.quote`
  instead of bash `printf %q`: pymobiledevice3 splits that string with `shlex.split`, which doesn't
  read bash's `$'\n'` form, so an argument with a line break or a tab was cut. (Builder's call.)
- **Storage**: per project, with the other Run options (`ProjectPrefs`): `ManagedConfigPath`
  (relative to the project folder when inside it) and `ManagedConfigOn` (default on).
- **UI**: under Environment variables: a path box with Choose... and a switch, and a line that says
  what was read ("4 keys: allowContactsSync, contacts, ...") or why it can't be.
- **Docs**: README feature line and how-it-works (Opening the app).

## Left to the builder

Wording, layout details, the exact error texts.
