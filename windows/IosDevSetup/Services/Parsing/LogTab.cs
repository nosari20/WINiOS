namespace IosDevSetup.Services;

/// <summary>The Device log tab's Start/Stop button: <see cref="Stop"/> shows Stop rather than Start.</summary>
public readonly record struct LogTabButton(bool Stop, bool Enabled);

/// <summary>
/// The Device log tab's button and status, from who holds the device log stream (<see cref="LogHolds"/>): the tab
/// itself, the latest command-line run or launch, a following log command.
/// </summary>
public static class LogTab
{
    /// <summary>Stop while the tab or the latest command-line run or launch holds the stream: Stop releases both.
    /// A following log command's hold isn't the tab's to drop (it ends by itself): when that is all that holds the
    /// stream, Start shows, to take the tab's own hold. Start is enabled when <paramref name="canStart"/>.</summary>
    public static LogTabButton Button(bool tabHolds, bool streamRunning, bool launchHolds, bool canStart) =>
        tabHolds || (streamRunning && launchHolds) ? new(Stop: true, Enabled: true) : new(Stop: false, Enabled: canStart);

    /// <summary>The status line's first part: what streams, and for whom.</summary>
    /// <param name="what">What the stream reads: "MyApp and its extensions", "all processes".</param>
    /// <param name="lines">Entries in the buffer.</param>
    public static string Status(bool tabHolds, bool streamRunning, string what, int lines) =>
        tabHolds ? $"Streaming {what}"
        : streamRunning ? $"Streaming {what} for the command line"
        : lines > 0 ? "Stopped" : "";
}
