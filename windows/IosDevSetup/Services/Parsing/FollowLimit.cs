using System.Globalization;

namespace IosDevSetup.Services;

/// <summary>How following the app's console (run/launch --console) ended.</summary>
public enum FollowEnd
{
    /// <summary>The app ended without a crash report (closed on the device, Stop, or it exited).</summary>
    AppQuit,
    /// <summary>The app ended and iOS wrote a crash report for it.</summary>
    AppCrashed,
    /// <summary>A line held the --until text.</summary>
    SawText,
    /// <summary>The --for time (or the default) passed.</summary>
    TimeUp,
    /// <summary>Detach in the window (or the command line went away): the app keeps running.</summary>
    Detached,
    /// <summary>Another command-line --console launch took the console.</summary>
    TakenOver,
}

/// <summary>
/// When run/launch --console stops following the app's output: when the app quits, at a line holding
/// <c>--until</c>'s text, or after <c>--for</c> (<see cref="DefaultFor"/> when neither is given; with only
/// --until, at most <see cref="Durations.Max"/>, so every follow ends by itself). Ending never stops the app.
/// </summary>
public sealed class FollowLimit(TimeSpan? forDuration, string? until, TimeSpan defaultFor)
{
    public const string ConsoleOption = "--console", ForOption = "--for", UntilOption = "--until";

    /// <summary>How long --console follows without --for or --until.</summary>
    public static readonly TimeSpan DefaultFor = TimeSpan.FromSeconds(60);

    /// <summary>What the window's Console tab and the previous follower get when a command-line launch takes the console.</summary>
    public const string TakenOverText = "Taken over by a command-line launch.";

    /// <summary>How long to follow at most.</summary>
    public TimeSpan Deadline { get; } = forDuration ?? (until == null ? defaultFor : Durations.Max);

    /// <summary>The --until text, or null.</summary>
    public string? Until => until;

    /// <summary>The line holds the --until text (ordinal, case-sensitive).</summary>
    public bool Matches(string line) => until != null && line.Contains(until, StringComparison.Ordinal);

    /// <summary>What's wrong with the request's --console, --for and --until (checked before the window starts,
    /// and again there); null when fine.</summary>
    public static string? RequestError(AgentRequest request)
    {
        var console = request.Has(ConsoleOption);
        if (request.Has(ForOption) && !console) return $"{ForOption} needs {ConsoleOption}.";
        if (request.Has(UntilOption) && !console) return $"{UntilOption} needs {ConsoleOption}.";
        if (!console) return null;
        if (!request.Wait) return $"{ConsoleOption} needs to wait: leave out {CommandSpecs.NoWaitOption}.";
        if (request.Value(ForOption) is { } text && Durations.Parse(text) == null) return BadDuration(text);
        if (request.Value(UntilOption) is { Length: 0 }) return $"{UntilOption} needs a text.";
        return null;
    }

    /// <summary>What a --for that isn't a duration gets (exit 2).</summary>
    public static string BadDuration(string text) =>
        $"{ForOption} {text}: write a duration such as 30s, 2m or 1500ms, at most {Durations.Max.TotalMinutes:0}m.";

    /// <summary>The request's follow (null without --console). Call <see cref="RequestError"/> first.</summary>
    public static FollowLimit? FromRequest(AgentRequest request) =>
        !request.Has(ConsoleOption) ? null
            : new FollowLimit(request.Value(ForOption) is { } text ? Durations.Parse(text) : null, request.Value(UntilOption), DefaultFor);

    /// <summary>The follow's result line.</summary>
    /// <param name="elapsed">For <see cref="FollowEnd.TimeUp"/>: how long it followed.</param>
    /// <param name="detail">For <see cref="FollowEnd.AppCrashed"/>: <see cref="CrashDetail"/>.</param>
    public static string Ended(FollowEnd end, TimeSpan elapsed, string? until, string? detail = null) => end switch
    {
        FollowEnd.AppQuit => "App quit.",
        FollowEnd.AppCrashed => $"App crashed: {detail ?? "Crash"}",
        FollowEnd.SawText => $"Stopped following: saw \"{until}\". The app is still running.",
        FollowEnd.TimeUp => $"Stopped following after {elapsed.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)} s. The app is still running.",
        FollowEnd.Detached => "Detached in the window. The app is still running.",
        _ => TakenOverText,
    };

    /// <summary>The command's exit code: 1 when the app crashed, else 0.</summary>
    public static int ExitCode(FollowEnd end) => end == FollowEnd.AppCrashed ? 1 : 0;

    /// <summary>"EXC_BREAKPOINT at ContentView.swift:12": the exception (or signal) and where, the source line when
    /// the key frame has one, else its symbol ("in MyApp + 0x1234").</summary>
    public static string CrashDetail(CrashReport crash)
    {
        var what = crash.ExceptionType ?? crash.Signal ?? "Crash";
        return crash.KeyFrame switch
        {
            { Location.Length: > 0 } frame => $"{what} at {frame.Location}",
            { } frame => $"{what} in {frame.DisplayName}",
            null => what,
        };
    }
}

/// <summary>
/// One command's follow of the console: prints each app line until the first end, which it keeps (a line holding
/// the text, the time, the client gone, or what the console reports through <see cref="End"/>). Any thread.
/// </summary>
/// <param name="beforeTimeUp">Called when the time is up, just before the follow ends, while lines still print (log
/// prints the entry it held back); not when the client is gone or the follow ended otherwise.</param>
public sealed class ConsoleFollower(FollowLimit limit, Action<string> report, Action? beforeTimeUp = null)
{
    private readonly object _gate = new();
    private readonly TaskCompletionSource<(FollowEnd End, string? Detail)> _ended =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _done;

    public bool IsDone { get { lock (_gate) return _done; } }

    /// <summary>A line the app printed: printed as it is; ends the follow when it holds the --until text.
    /// Nothing is printed once it has ended.</summary>
    public void OnLine(string line)
    {
        lock (_gate)
        {
            if (_done) return;
            report(line);
            if (!limit.Matches(line)) return;
            _done = true;
        }
        _ended.TrySetResult((FollowEnd.SawText, null));
    }

    /// <summary>Ends the follow, unless it already ended (the first end counts).</summary>
    public void End(FollowEnd end, string? detail = null)
    {
        lock (_gate)
        {
            if (_done) return;
            _done = true;
        }
        _ended.TrySetResult((end, detail));
    }

    /// <summary>Waits for the end; <see cref="FollowEnd.TimeUp"/> after the limit's deadline, <see cref="FollowEnd.Detached"/>
    /// when <paramref name="clientGone"/> is cancelled (the command line went away: nothing is left to tell).</summary>
    public async Task<(FollowEnd End, string? Detail)> WaitAsync(CancellationToken clientGone)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(clientGone);
        using (clientGone.Register(() => End(FollowEnd.Detached)))
        {
            var timeUp = Task.Delay(limit.Deadline, timer.Token);
            if (await Task.WhenAny(_ended.Task, timeUp) == timeUp && timeUp.IsCompletedSuccessfully)
            {
                if (!IsDone) beforeTimeUp?.Invoke();
                End(FollowEnd.TimeUp);
            }
            timer.Cancel();
        }
        return await _ended.Task;
    }
}
