using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>
/// Sets a project up for VS Code: build tasks that run through this app (Ctrl+Shift+B builds, errors go to
/// VS Code's Problems panel), the Swift and WSL extensions recommended, and the build folders kept out of
/// search. Files the user wrote are kept: only missing ones, or ones this app wrote, are written.
/// </summary>
/// <remarks>
/// tasks.json names this PC's copy of the app, so it is kept out of git (.gitignore) and rewritten when a
/// project opens in a copy of the app that is somewhere else (<see cref="RefreshTasks"/>).
/// </remarks>
public static class VsCodeSetup
{
    private const string Marker = "Written by iOS Dev Setup";
    private const string TasksIgnore = ".vscode/tasks.json";

    /// <summary>Writes the files; returns what was done, for a notice ("Wrote tasks.json and settings.json").</summary>
    /// <param name="exe">This copy of the app.</param>
    /// <param name="linuxExe">The same as WSL sees it (/mnt/c/...); null when WSL can't reach it.</param>
    public static string Write(string projectFolder, string exe, string? linuxExe, Action<string> log)
    {
        var folder = Path.Combine(projectFolder, ".vscode");
        Directory.CreateDirectory(folder);
        var written = new List<string>();
        var kept = new List<string>();
        void Put(string name, string text)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path) && !File.ReadAllText(path).Contains(Marker, StringComparison.Ordinal))
            {
                kept.Add(name);
                log($"Kept .vscode\\{name}: it isn't one iOS Dev Setup wrote.");
                return;
            }
            File.WriteAllText(path, text.ReplaceLineEndings("\n"));
            written.Add(name);
            log($"Wrote .vscode\\{name}");
        }

        Put("tasks.json", Tasks(exe, linuxExe));
        Put("extensions.json", $$"""
            {
              // {{Marker}}.
              "recommendations": ["swiftlang.swift-vscode", "ms-vscode-remote.remote-wsl"]
            }
            """);
        Put("settings.json", $$"""
            {
              // {{Marker}}: the build folders stay out of search and file watching.
              "files.watcherExclude": { "**/.build/**": true, "**/xtool/**": true },
              "search.exclude": { "**/.build": true, "**/xtool": true }
            }
            """);
        if (KeepTasksOutOfGit(projectFolder)) log($"Added {TasksIgnore} to .gitignore: it names this PC's copy of iOS Dev Setup.");

        var text = written.Count > 0 ? "Wrote " + Join(written) : "Nothing to write";
        if (kept.Count > 0) text += $" (kept your {Join(kept)})";
        return text;
    }

    /// <summary>
    /// Rewrites the project's tasks.json when this app wrote it for a copy of the app that is elsewhere (the
    /// exe was moved, or the project came from another PC). True when it was rewritten. A tasks.json the
    /// user wrote, or none, is left alone, and so is one that names this copy, with the user's changes.
    /// </summary>
    public static bool RefreshTasks(string projectFolder, string exe, string? linuxExe)
    {
        var path = Path.Combine(projectFolder, ".vscode", "tasks.json");
        try
        {
            if (!File.Exists(path)) return false;
            var current = File.ReadAllText(path);
            if (!current.Contains(Marker, StringComparison.Ordinal)) return false;
            // It names this copy: for Windows, and for WSL when it has a part for WSL.
            var namesThisCopy = current.Contains(Json(exe), StringComparison.Ordinal)
                && (!current.Contains("\"linux\"", StringComparison.Ordinal)
                    || linuxExe != null && current.Contains(Json(linuxExe), StringComparison.Ordinal));
            if (namesThisCopy) return false;
            File.WriteAllText(path, Tasks(exe, linuxExe).ReplaceLineEndings("\n"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // read-only or locked: the tasks keep working until the exe moves
        }
    }

    // Adds the tasks to an existing .gitignore (none is created): true when it was added.
    private static bool KeepTasksOutOfGit(string projectFolder)
    {
        var path = Path.Combine(projectFolder, ".gitignore");
        if (!File.Exists(path)) return false;
        var text = File.ReadAllText(path);
        if (text.ReplaceLineEndings("\n").Split('\n').Any(l => l.Trim() is TasksIgnore or "/" + TasksIgnore or ".vscode/" or ".vscode"))
            return false;
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var separator = text.Length == 0 || text.EndsWith('\n') ? "" : newline;
        File.AppendAllText(path, separator + "# iOS Dev Setup's VS Code tasks name this PC's copy of the app" + newline + TasksIgnore + newline);
        return true;
    }

    private static string Join(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    private static string Json(string value) => "\"" + JsonEncodedText.Encode(value) + "\"";

    /// <summary>
    /// The tasks: "process" tasks run iOSDevSetup.exe directly (VS Code waits for it). In a WSL window the
    /// same exe runs through WSL's interop, with the /mnt path, and prints WSL paths so the Problems
    /// panel can open the files.
    /// </summary>
    public static string Tasks(string exe, string? linuxExe)
    {
        var windows = Json(exe);
        string Task(string label, string command, string group, bool isDefault, string reveal) => $$"""
                {
                  "label": {{Json(label)}},
                  "type": "process",
                  "command": {{windows}},
                  "args": [{{Json(command)}}, "--project", "${workspaceFolder}"],{{(linuxExe == null ? "" : $$"""

                  "linux": {
                    "command": {{Json(linuxExe)}},
                    "args": [{{Json(command)}}, "--project", "${workspaceFolder}", "--paths", "wsl"]
                  },
            """)}}
                  {{(group.Length > 0 ? $"\"group\": {{ \"kind\": \"{group}\", \"isDefault\": {(isDefault ? "true" : "false")} }}," : "")}}
                  "presentation": { "reveal": "{{reveal}}", "clear": true },
                  "problemMatcher": {
                    "owner": "swift",
                    "fileLocation": "absolute",
                    "pattern": {
                      "regexp": "^(.*?):(\\d+):(\\d+): (error|warning|note): (.*)$",
                      "file": 1, "line": 2, "column": 3, "severity": 4, "message": 5
                    }
                  }
                }
            """;
        return $$"""
            {
              // {{Marker}}: Ctrl+Shift+B builds the app through iOS Dev Setup; errors show in Problems.
              // Terminal > Run Task has Run on device, Test and Stop.
              "version": "2.0.0",
              "tasks": [
            {{Task("iOS: Build", "build", "build", true, "silent")}},
            {{Task("iOS: Run on device", "run", "build", false, "silent")}},
            {{Task("iOS: Test", "test", "test", true, "always")}},
            {{Task("iOS: Stop", "stop", "", false, "never")}}
              ]
            }
            """;
    }
}
