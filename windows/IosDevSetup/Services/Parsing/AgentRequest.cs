using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>How a command's option is written.</summary>
public enum OptionKind
{
    /// <summary>Alone: --console.</summary>
    Flag,
    /// <summary>With a value; given twice, the last one counts: --out shot.png.</summary>
    Value,
    /// <summary>With a value, as many times as wanted, kept in order: --arg a --arg b.</summary>
    Repeated,
}

/// <summary>
/// What a command takes: its positional arguments (how many) and its own options (the common ones,
/// <see cref="CommandSpecs.Common"/>, apply to every command).
/// </summary>
/// <param name="OneAtATime">It uses the build service: refused (busy, exit 4) while a command runs.</param>
public sealed record CommandSpec(string Name, int MinPositional, int MaxPositional,
    IReadOnlyDictionary<string, OptionKind> Options, bool OneAtATime)
{
    /// <summary>Makes the project given the window's open project before it runs (commands that build).</summary>
    public bool OpensProject { get; init; }
}

/// <summary>The commands iOSDevSetup.exe runs, in the order the help lists them.</summary>
public static class CommandSpecs
{
    public const string ProjectOption = "--project", PathsOption = "--paths", NoWaitOption = "--no-wait";

    /// <summary>Options every command takes.</summary>
    public static readonly IReadOnlyDictionary<string, OptionKind> Common = new Dictionary<string, OptionKind>
    {
        [ProjectOption] = OptionKind.Value,
        [PathsOption] = OptionKind.Value,
        [NoWaitOption] = OptionKind.Flag,
    };

    private static readonly IReadOnlyDictionary<string, OptionKind> None = new Dictionary<string, OptionKind>();

    // One-shot launch options (run, launch): they replace the saved Run options for that launch.
    private static readonly IReadOnlyDictionary<string, OptionKind> Launch = new Dictionary<string, OptionKind>
    {
        [LaunchOptions.ArgOption] = OptionKind.Repeated,
        [LaunchOptions.EnvOption] = OptionKind.Repeated,
        [LaunchOptions.ManagedConfigOption] = OptionKind.Value,
        // Follow the app's output (FollowLimit).
        [FollowLimit.ConsoleOption] = OptionKind.Flag,
        [FollowLimit.ForOption] = OptionKind.Value,
        [FollowLimit.UntilOption] = OptionKind.Value,
    };

    /// <summary>The commands in declaration order (the help's order).</summary>
    public static readonly IReadOnlyList<CommandSpec> Ordered =
    [
        new("build", 0, 0, None, OneAtATime: true) { OpensProject = true },
        new("run", 0, 0, Launch, OneAtATime: true) { OpensProject = true },
        // Opens the installed app of that project, without building.
        new("launch", 0, 0, Launch, OneAtATime: true) { OpensProject = true },
        new("test", 0, 0, None, OneAtATime: true) { OpensProject = true },
        // Stop is never busy and never switches the project: it stops whatever runs.
        new("stop", 0, 0, None, OneAtATime: false),
        new("ipa", 0, 0, None, OneAtATime: true) { OpensProject = true },
        new("clean", 0, 0, None, OneAtATime: true) { OpensProject = true },
        // Never busy, never switches the project: it works while a build runs.
        new("screenshot", 0, 0, new Dictionary<string, OptionKind> { [ScreenGeometry.OutOption] = OptionKind.Value }, OneAtATime: false),
        // Touch (TouchFormat): never busy, never switch the project; positions are the last screenshot's pixels.
        new("tap", 2, 2, None, OneAtATime: false),
        new("swipe", 4, 4, new Dictionary<string, OptionKind> { [TouchFormat.MsOption] = OptionKind.Value }, OneAtATime: false),
        new("type", 1, 1, None, OneAtATime: false),
        new("press", 1, 1, None, OneAtATime: false),
        // Never busy, never switches the project: prints (and follows) the app's device log.
        new("log", 0, 0, new Dictionary<string, OptionKind>
        {
            [LogFormat.LevelOption] = OptionKind.Value,
            [LogFormat.AllProcessesOption] = OptionKind.Flag,
            [LogFormat.GrepOption] = OptionKind.Value,
            [FollowLimit.ForOption] = OptionKind.Value,
            [FollowLimit.UntilOption] = OptionKind.Value,
        }, OneAtATime: false),
        // Never busy, never switches the project: prints the app's crash reports with their lines.
        new("crashes", 0, 0, new Dictionary<string, OptionKind>
        {
            [CrashFormat.SinceOption] = OptionKind.Value,
            [CrashFormat.AllAppsOption] = OptionKind.Flag,
        }, OneAtATime: false),
        // They make the project, then open it themselves.
        new("new", 1, 1, new Dictionary<string, OptionKind>
        {
            [ProjectInit.BundleIdOption] = OptionKind.Value,
            [ProjectInit.InOption] = OptionKind.Value,
            [ProjectInit.TemplateOption] = OptionKind.Value,
            [ProjectInit.GitOption] = OptionKind.Flag,
        }, OneAtATime: true),
        new("init", 0, 0, new Dictionary<string, OptionKind>
        {
            [ProjectInit.BundleIdOption] = OptionKind.Value,
            [ProjectInit.NameOption] = OptionKind.Value,
            [ProjectInit.TemplateOption] = OptionKind.Value,
            [ProjectInit.GitOption] = OptionKind.Flag,
        }, OneAtATime: true),
    ];

    /// <summary>What a one-at-a-time command must wait for (the running command's title, or "creating a
    /// project"); null when it can run. Checked before the command's project is opened.</summary>
    public static string? BusyWith(CommandSpec spec, string? runningCommand, bool creating) =>
        !spec.OneAtATime ? null : runningCommand ?? (creating ? "creating a project" : null);

    /// <summary>The commands by name.</summary>
    public static readonly IReadOnlyDictionary<string, CommandSpec> All = Ordered.ToDictionary(spec => spec.Name, StringComparer.Ordinal);
}

/// <summary>
/// A command as the command line sends it to the window ("agent\t&lt;json&gt;"): the common options
/// (project, path style, waiting), the positional arguments and the command's own options (a flag has
/// an empty list; a value option one value; a repeated option its values in order).
/// </summary>
public sealed record AgentRequest(string Command, string? Project, bool WslPaths, bool Wait,
    IReadOnlyList<string> Positional, IReadOnlyDictionary<string, IReadOnlyList<string>> Options)
{
    /// <summary>The option was given.</summary>
    public bool Has(string option) => Options.ContainsKey(option);

    /// <summary>The option's (last) value, or null.</summary>
    public string? Value(string option) => Options.TryGetValue(option, out var values) && values.Count > 0 ? values[^1] : null;

    /// <summary>Reads the arguments after <paramref name="command"/>. Error: what to print (exit code 2).</summary>
    public static (AgentRequest? Request, string? Error) Parse(string command, IReadOnlyList<string> args) =>
        CommandSpecs.All.TryGetValue(command, out var spec) ? Parse(spec, args)
            : (null, $"Unknown command: {command} (commands: {string.Join(", ", CommandSpecs.Ordered.Select(s => s.Name))}).");

    /// <summary>Reads the arguments after the command <paramref name="spec"/> describes. "--" ends the
    /// options: what follows is positional, even when it starts with "--".</summary>
    public static (AgentRequest? Request, string? Error) Parse(CommandSpec spec, IReadOnlyList<string> args)
    {
        string? project = null;
        bool wslPaths = false, wait = true, optionsEnded = false;
        var positional = new List<string>();
        var options = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (optionsEnded || !arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (spec.MaxPositional == 0) return (null, $"Unknown argument for {spec.Name}: {arg}");
                positional.Add(arg);
                continue;
            }
            if (arg == "--") { optionsEnded = true; continue; }

            OptionKind kind;
            if (CommandSpecs.Common.TryGetValue(arg, out var common)) kind = common;
            else if (!spec.Options.TryGetValue(arg, out kind)) return (null, $"Unknown option for {spec.Name}: {arg}");

            string? value = null;
            if (kind != OptionKind.Flag)
            {
                if (i + 1 >= args.Count) return (null, $"{arg} needs a value.");
                value = args[++i];
            }
            switch (arg)
            {
                case CommandSpecs.ProjectOption: project = value; continue;
                case CommandSpecs.PathsOption:
                    if (value is not ("windows" or "wsl")) return (null, $"Unknown value for {CommandSpecs.PathsOption}: {value} (windows or wsl).");
                    wslPaths = value == "wsl";
                    continue;
                case CommandSpecs.NoWaitOption: wait = false; continue;
            }
            options[arg] = kind switch
            {
                OptionKind.Flag => [],
                OptionKind.Value => [value!],
                _ => [.. options.GetValueOrDefault(arg) ?? [], value!],
            };
        }
        if (positional.Count < spec.MinPositional || positional.Count > spec.MaxPositional)
        {
            var wanted = spec.MinPositional == spec.MaxPositional ? $"{spec.MinPositional}" : $"{spec.MinPositional} to {spec.MaxPositional}";
            return (null, $"{spec.Name} takes {wanted} argument{(spec.MaxPositional == 1 ? "" : "s")}, not {positional.Count}.");
        }
        return (new AgentRequest(spec.Name, project, wslPaths, wait, positional, options), null);
    }

    /// <summary>One line of JSON (no raw newline or tab), for the pipe.</summary>
    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("command", Command);
            if (Project != null) json.WriteString("project", Project);
            json.WriteBoolean("wslPaths", WslPaths);
            json.WriteBoolean("wait", Wait);
            json.WriteStartArray("positional");
            foreach (var arg in Positional) json.WriteStringValue(arg);
            json.WriteEndArray();
            json.WriteStartObject("options");
            foreach (var (name, values) in Options)
            {
                json.WriteStartArray(name);
                foreach (var value in values) json.WriteStringValue(value);
                json.WriteEndArray();
            }
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The request <see cref="ToJson"/> wrote; null when it isn't one.</summary>
    public static AgentRequest? FromJson(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("command", out var command) || command.ValueKind != JsonValueKind.String) return null;

            string? project = null;
            if (root.TryGetProperty("project", out var p) && p.ValueKind != JsonValueKind.Null)
                project = p.ValueKind == JsonValueKind.String ? p.GetString() : throw new FormatException();

            var positional = Strings(root, "positional");
            var options = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            if (root.TryGetProperty("options", out var o))
            {
                if (o.ValueKind != JsonValueKind.Object) return null;
                foreach (var option in o.EnumerateObject()) options[option.Name] = Strings(option.Value);
            }
            return new AgentRequest(command.GetString()!, project, Bool(root, "wslPaths", false), Bool(root, "wait", true), positional, options);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }

        static bool Bool(JsonElement root, string name, bool fallback) =>
            root.TryGetProperty(name, out var value) ? value.GetBoolean() : fallback;   // not a bool: InvalidOperationException

        static IReadOnlyList<string> Strings(JsonElement element, string? name = null)
        {
            if (name != null && !element.TryGetProperty(name, out element)) return [];
            if (element.ValueKind != JsonValueKind.Array) throw new FormatException();
            return [.. element.EnumerateArray().Select(item =>
                item.ValueKind == JsonValueKind.String ? item.GetString()! : throw new FormatException())];
        }
    }
}

/// <summary>Durations on the command line: 30s, 2m, 1500ms.</summary>
public static partial class Durations
{
    /// <summary>The longest duration accepted.</summary>
    public static readonly TimeSpan Max = TimeSpan.FromMinutes(60);

    /// <summary>A whole number with ms, s or m; above zero and at most an hour. Null otherwise.</summary>
    public static TimeSpan? Parse(string text)
    {
        if (DurationRegex().Match(text) is not { Success: true } m
            || !long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count <= 0 || count > Max.TotalMilliseconds)
            return null;
        var duration = m.Groups[2].Value switch
        {
            "ms" => TimeSpan.FromMilliseconds(count),
            "s" => TimeSpan.FromSeconds(count),
            _ => TimeSpan.FromMinutes(count),
        };
        return duration <= Max ? duration : null;
    }

    [GeneratedRegex("^([0-9]+)(ms|s|m)$")]
    private static partial Regex DurationRegex();

    /// <summary>The longest look back for crashes --since.</summary>
    public static readonly TimeSpan MaxSince = TimeSpan.FromDays(30);

    /// <summary>How far back crashes --since looks: a whole number with ms, s, m, h or d; above zero and at most
    /// 30 days. Null otherwise. (<see cref="Parse"/>, for following, stays within an hour.)</summary>
    public static TimeSpan? ParseSince(string text)
    {
        if (SinceRegex().Match(text) is not { Success: true } m
            || !long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            return null;
        long unitMs = m.Groups[2].Value switch
        {
            "ms" => 1,
            "s" => 1000,
            "m" => 60_000,
            "h" => 3_600_000,
            _ => 86_400_000,
        };
        // Checked against the limit in the unit given, before converting: a huge count must not overflow.
        if (count <= 0 || count > (long)MaxSince.TotalMilliseconds / unitMs) return null;
        return TimeSpan.FromMilliseconds(count * unitMs);
    }

    [GeneratedRegex("^([0-9]+)(ms|s|m|h|d)$")]
    private static partial Regex SinceRegex();
}
