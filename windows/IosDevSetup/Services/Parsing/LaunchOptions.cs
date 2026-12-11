using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// Launch options given on the command line (run, launch) for one launch: <c>--arg</c> values (one argument
/// each), <c>--env KEY=VALUE</c> values and a managed app configuration (the plist's text). When any is given,
/// none of the saved Run options is used for that launch, and nothing is saved.
/// </summary>
public sealed record OneShotLaunch(IReadOnlyList<string> Args, IReadOnlyList<string> Env, string? ManagedConfigXml)
{
    /// <summary>Nothing given: the saved Run options apply.</summary>
    public bool IsEmpty => Args.Count == 0 && Env.Count == 0 && ManagedConfigXml == null;
}

/// <summary>
/// The options launch-app.sh gets after the bundle ID: "--env 'KEY=value'"..., the managed app configuration,
/// then the arguments. From the project's saved Run options (Project settings > Run) or from the command line.
/// </summary>
public static partial class LaunchOptions
{
    public const string ArgOption = "--arg", EnvOption = "--env", ManagedConfigOption = "--managed-config";

    /// <summary>What the Output panel says when the command line's options replace the saved ones.</summary>
    public const string FromCommandLineNote = "Launch options from the command line (saved Run options not used).";

    /// <summary>
    /// The saved Run options: each environment line holding "=" (not a "#" comment) as --env, the managed
    /// configuration's argument (<see cref="ManagedConfig.Argument"/>, or null), then the arguments as typed
    /// (shell syntax: quotes work; a hand-typed -com.apple.configuration.managed comes last and wins).
    /// </summary>
    public static string FromSaved(string environmentLines, string? managedArgument, string typedArguments)
    {
        var parts = environmentLines
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Contains('=') && !l.StartsWith('#'))
            .Select(l => "--env " + WslArgs.Quote(l)).ToList();
        if (managedArgument != null) parts.Add(managedArgument);
        if (typedArguments.Trim() is { Length: > 0 } args) parts.Add(args);
        return string.Join(' ', parts);
    }

    /// <summary>The command line's options, each value quoted once. Throws <see cref="FormatException"/> for an
    /// --env value that isn't KEY=VALUE, or a managed configuration that can't be passed.</summary>
    public static string FromOneShot(OneShotLaunch launch)
    {
        var parts = new List<string>();
        foreach (var env in launch.Env)
        {
            if (EnvError(env) is { } bad) throw new FormatException(bad);
            parts.Add("--env " + WslArgs.Quote(env));
        }
        if (launch.ManagedConfigXml != null) parts.Add(ManagedConfig.Argument(launch.ManagedConfigXml));
        parts.AddRange(launch.Args.Select(WslArgs.Quote));
        return string.Join(' ', parts);
    }

    /// <summary>Why an --env value can't be used (KEY=VALUE, KEY a letter or _ then letters, digits, _); null when fine.</summary>
    public static string? EnvError(string value)
    {
        var equals = value.IndexOf('=', StringComparison.Ordinal);
        if (equals < 0) return $"{EnvOption} {value}: write it as KEY=VALUE.";
        return EnvKeyRegex().IsMatch(value[..equals]) ? null
            : $"{EnvOption} {value}: the name before = must be a letter or _, then letters, digits or _.";
    }

    /// <summary>What's wrong with the request's --env values (checked before the window starts, and again
    /// there); null when fine.</summary>
    public static string? RequestError(AgentRequest request) =>
        request.Options.TryGetValue(EnvOption, out var envs)
            ? envs.Select(EnvError).FirstOrDefault(error => error != null)
            : null;

    /// <summary>
    /// The request's launch options as launch-app.sh's arguments, reading --managed-config's file now (a relative
    /// path is from <paramref name="projectDir"/>). Options null: none given, the saved ones apply. Error: what's
    /// wrong, naming the value or file (exit code 2).
    /// </summary>
    public static (string? Options, string? Error) FromRequest(AgentRequest request, string projectDir)
    {
        if (RequestError(request) is { } bad) return (null, bad);
        string? xml = null, path = null;
        if (request.Value(ManagedConfigOption) is { } stored)
        {
            if (stored.Trim().Length == 0) return (null, $"{ManagedConfigOption} needs a .plist file.");
            path = stored;
            try
            {
                path = ManagedConfig.ResolvePath(projectDir, stored);
                xml = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return (null, ManagedConfigError(path, "it doesn't exist."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return (null, ManagedConfigError(path, ex.Message));
            }
        }
        var launch = new OneShotLaunch(request.Options.GetValueOrDefault(ArgOption) ?? [],
            request.Options.GetValueOrDefault(EnvOption) ?? [], xml);
        if (launch.IsEmpty) return (null, null);
        try
        {
            return (FromOneShot(launch), null);
        }
        catch (FormatException ex)   // only the managed configuration is left to refuse: --env was checked above
        {
            return (null, ManagedConfigError(path ?? "", ex.Message));
        }
    }

    private static string ManagedConfigError(string path, string reason) =>
        $"{ManagedConfigOption} {path} can't be used: {reason}";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex EnvKeyRegex();
}
