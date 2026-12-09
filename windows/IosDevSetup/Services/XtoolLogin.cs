using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public sealed record AppleTeam(int Index, string Name, string Id);

/// <param name="Error">Readable reason, or null when cancelled.</param>
/// <param name="Details">xtool's own error text (HTML pages reduced to their title), for copying.</param>
public sealed record LoginResult(bool Ok, string? Error, string? Summary, string? Details = null);

/// <summary>
/// Runs <c>xtool auth login --mode password</c> over pipes and answers its prompts:
/// "Apple ID: ", "Password: ", "Code: " (two-factor) and "Choice (0-N): " (team).
/// The password is written to xtool's stdin only: it is never on a command line, logged or stored.
/// xtool saves its own session token in ~/.config/xtool/data/XTLAuthToken inside WSL.
/// </summary>
public sealed partial class XtoolLogin
{
    /// <summary>Asks the user for the two-factor code. Gets any warning xtool printed. Returns null to cancel.</summary>
    public required Func<string?, Task<string?>> AskCode { get; init; }

    /// <summary>Asks the user to pick a team. Returns the team's index, or null to cancel.</summary>
    public required Func<IReadOnlyList<AppleTeam>, Task<int?>> AskTeam { get; init; }

    /// <summary>Short progress text for the UI.</summary>
    public Action<string>? Progress { get; init; }

    /// <summary>The xtool to run. IOSDEVSETUP_XTOOL (a WSL path) replaces it for testing the dialog.</summary>
    private static string XtoolCommand =>
        Environment.GetEnvironmentVariable("IOSDEVSETUP_XTOOL") is { Length: > 0 } fake ? Wsl.Quote(fake) : "xtool";

    private readonly StringBuilder _out = new();
    private readonly SemaphoreSlim _changed = new(0);
    private volatile bool _eof;

    [GeneratedRegex(@"Choice \((\d+)-(\d+)\): ")]
    private static partial Regex ChoicePrompt();

    [GeneratedRegex(@"^(\d+): (.*) \(([^()]+)\)\s*$", RegexOptions.Multiline)]
    private static partial Regex TeamLine();

    [GeneratedRegex(@"^warning: (.+(?:\n {2,}.+)*)", RegexOptions.Multiline)]
    private static partial Regex WarningLine();

    // xtool's HTTPResponseError: "POST https://gsa.apple.com/grandslam/GsService2 failed: HTTP 503 ..."
    [GeneratedRegex(@"\b(GET|POST|PUT|PATCH|DELETE) (https?://\S+) failed: HTTP (\d{3})")]
    private static partial Regex HttpFailure();

    [GeneratedRegex(@"<html.*?</html>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HtmlPage();

    [GeneratedRegex(@"<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTitle();

    public async Task<LoginResult> RunAsync(string distro, string appleId, string password, CancellationToken ct)
    {
        var psi = ProcessRunner.CreateStartInfo(Wsl.Exe,
            Wsl.BashArgs(distro, $"exec {XtoolCommand} auth login --mode password"));
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (Exception ex) { return new(false, $"Couldn't start WSL: {ex.Message}", null); }

        using var killOnCancel = ct.Register(() => { try { process.Kill(entireProcessTree: true); } catch { } });
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var pump = PumpAsync(process.StandardOutput);

        var consumed = 0;
        bool sentUser = false, sentPassword = false;
        Progress?.Invoke("Starting xtool...");
        try
        {
            while (true)
            {
                var segment = Snapshot(consumed);

                if (!sentUser && !sentPassword && segment.Contains("Apple ID: "))
                {
                    consumed = Length;
                    await WriteAsync(process, appleId);
                    sentUser = true;
                    continue;
                }
                if (!sentPassword && segment.Contains("Password: "))
                {
                    consumed = Length;
                    await WriteAsync(process, password);
                    sentPassword = true;
                    Progress?.Invoke("Signing in to Apple...");
                    continue;
                }
                if (sentPassword && segment.Contains("Code: "))
                {
                    // Lines printed just before the prompt (such as a warning) arrive right after it.
                    await WaitForOutputAsync(TimeSpan.FromMilliseconds(600), ct);
                    consumed = Length;
                    var warning = WarningLine().Match(Snapshot(0)) is { Success: true } w
                        ? Regex.Replace(w.Groups[1].Value, @"\s+", " ") : null;
                    var code = await AskCode(warning);
                    if (string.IsNullOrWhiteSpace(code)) return Cancel(process);
                    Progress?.Invoke("Checking the code...");
                    await WriteAsync(process, code.Trim());
                    continue;
                }
                if (sentPassword && ChoicePrompt().Match(segment) is { Success: true } choice)
                {
                    var expected = int.Parse(choice.Groups[2].Value) - int.Parse(choice.Groups[1].Value) + 1;
                    var teams = ParseTeams(Snapshot(0));
                    var deadline = DateTime.UtcNow.AddSeconds(3);
                    while (teams.Count < expected && DateTime.UtcNow < deadline && !_eof)
                    {
                        await WaitForOutputAsync(TimeSpan.FromMilliseconds(300), ct);
                        teams = ParseTeams(Snapshot(0));
                    }
                    if (teams.Count == 0)
                        teams = Enumerable.Range(0, expected).Select(i => new AppleTeam(i, $"Team {i + 1}", "?")).ToList();
                    consumed = Length;
                    var index = await AskTeam(teams);
                    if (index == null) return Cancel(process);
                    Progress?.Invoke("Saving the sign-in...");
                    await WriteAsync(process, index.Value.ToString());
                    continue;
                }

                if (_eof) break;
                await _changed.WaitAsync(ct);
            }

            await pump;
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return new(false, null, null);
        }

        var output = Snapshot(0);
        var error = (await stderr).Trim();
        if (process.ExitCode == 0 && output.Contains("Logged in."))
        {
            var details = output[(output.LastIndexOf("Logged in.", StringComparison.Ordinal) + 10)..]
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => l.TrimStart('-', ' '));
            return new(true, null, string.Join(" · ", details));
        }
        var raw = error.Length > 0 ? error : output.Trim();
        return new(false, Explain(raw), null, Clean(raw));
    }

    private static LoginResult Cancel(Process process)
    {
        try { process.Kill(entireProcessTree: true); } catch { }
        return new(false, null, null);
    }

    private static async Task WriteAsync(Process process, string value)
    {
        await process.StandardInput.WriteAsync(value + "\n");
        await process.StandardInput.FlushAsync();
    }

    private async Task PumpAsync(StreamReader reader)
    {
        var buffer = new char[2048];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer)) > 0)
            {
                lock (_out) _out.Append(buffer, 0, n);
                _changed.Release();
            }
        }
        catch { }
        finally
        {
            _eof = true;
            _changed.Release();
        }
    }

    private int Length { get { lock (_out) return _out.Length; } }

    private string Snapshot(int from)
    {
        lock (_out) return _out.ToString(from, _out.Length - from).Replace("\r", "");
    }

    private async Task WaitForOutputAsync(TimeSpan time, CancellationToken ct)
    {
        try { await _changed.WaitAsync(time, ct); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    private static List<AppleTeam> ParseTeams(string text) =>
        TeamLine().Matches(text)
            .Select(m => new AppleTeam(int.Parse(m.Groups[1].Value), m.Groups[2].Value, m.Groups[3].Value))
            .ToList();

    /// <summary>xtool's error text with HTML error pages reduced to their title.</summary>
    private static string Clean(string error) =>
        HtmlPage().Replace(error, m => HtmlTitle().Match(m.Value) is { Success: true } t
            ? $"[page: {t.Groups[1].Value.Trim()}]" : "[HTML page]").Trim();

    /// <summary>Turns xtool's error text into something readable.</summary>
    public static string Explain(string error)
    {
        var text = error.StartsWith("Error: ", StringComparison.Ordinal) ? error[7..] : error;
        if (text.Contains("incorrectVerificationCode")) return "The verification code was wrong or expired. Try again.";
        if (text.Contains("userCancelled")) return "Sign-in was cancelled.";
        if (text.Contains("No development teams found"))
            return "This Apple ID has no development team. Sign in once at developer.apple.com to accept the terms, then try again.";

        if (HttpFailure().Match(text) is { Success: true } http)
        {
            var url = http.Groups[2].Value;
            var code = http.Groups[3].Value;
            var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
            var who = host.Contains("ani", StringComparison.OrdinalIgnoreCase) && !host.EndsWith("apple.com", StringComparison.Ordinal)
                    ? "The Anisette server xtool uses (a third-party service)"
                : url.Contains("/auth/verify", StringComparison.Ordinal) ? "Apple's two-factor service"
                : host == "gsa.apple.com" ? "Apple's sign-in server"
                : host.StartsWith("developerservices", StringComparison.Ordinal) ? "Apple's developer service"
                : host;
            var message = $"{who} answered HTTP {code} ({host}).";
            return code switch
            {
                "503" when host.EndsWith("apple.com", StringComparison.Ordinal) => message +
                    " Apple sends this when it refuses requests from unofficial tools such as xtool, or when it is busy. " +
                    "It is often temporary: wait a few minutes and try again. Earlier lasting refusals were fixed by xtool updates.",
                "503" or "502" or "504" => message + " The server is down or overloaded. Try again later.",
                "401" or "403" => message + " Apple refused the request. Check the Apple ID and password, then try again.",
                _ => message,
            };
        }
        return text.Length == 0 ? "xtool stopped without saying why." : Clean(text);
    }
}
