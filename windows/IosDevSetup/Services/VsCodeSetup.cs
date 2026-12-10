using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>
/// Sets a project up for VS Code: build tasks that run through this app (Ctrl+Shift+B builds, errors go to
/// VS Code's Problems panel), the Swift and WSL extensions recommended, and the build folders kept out of
/// search. Files the user wrote are kept: only missing ones, or ones this app wrote, are written.
/// </summary>
public static class VsCodeSetup
{
    private const string Marker = "Written by iOS Dev Setup";

    /// <summary>Writes the files; returns what was done, for a notice ("Wrote tasks.json and settings.json").</summary>
    public static string Write(string projectFolder, Action<string> log)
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

        Put("tasks.json", Tasks(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "iOSDevSetup.exe")));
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

        var text = written.Count > 0 ? "Wrote " + Join(written) : "Nothing to write";
        if (kept.Count > 0) text += $" (kept your {Join(kept)})";
        return text;
    }

    private static string Join(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    private static string Json(string value) => "\"" + JsonEncodedText.Encode(value) + "\"";

    /// <summary>
    /// The tasks: "process" tasks run iOSDevSetup.exe directly (VS Code waits for it). In a WSL window the
    /// same exe runs through WSL's interop, with the /mnt path, and prints WSL paths so the Problems
    /// panel can open the files.
    /// </summary>
    public static string Tasks(string exe)
    {
        var windows = Json(exe);
        var linux = Json(Wsl.ToWslPath(exe));
        string Task(string label, string command, string group, bool isDefault, string reveal) => $$"""
                {
                  "label": {{Json(label)}},
                  "type": "process",
                  "command": {{windows}},
                  "args": [{{Json(command)}}, "--project", "${workspaceFolder}"],
                  "linux": {
                    "command": {{linux}},
                    "args": [{{Json(command)}}, "--project", "${workspaceFolder}", "--paths", "wsl"]
                  },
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
