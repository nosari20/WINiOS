namespace IosDevSetup.Services;

/// <summary>The Device log tab's Start/Stop button: <see cref="Stop"/> shows Stop rather than Start.</summary>
public readonly record struct LogTabButton(bool Stop, bool Enabled);

/// <summary>
/// The Device log tab's button and status, from who holds the device log stream (<see cref="LogHolds"/>): the tab
/// itself, the latest command-line run or launch, a following log command.
/// </summary>
public static class LogTab
{
    /// <summary>Stop while the stream runs, whoever holds it: Stop releases the tab's hold and the command-line
    /// launch's. A following log command's hold isn't the tab's to drop (it ends by itself): when that is all that
    /// holds the stream, Stop shows, disabled. Start otherwise, enabled when <paramref name="canStart"/>.</summary>
    public static LogTabButton Button(bool tabHolds, bool streamRunning, bool launchHolds, bool canStart) =>
        tabHolds || streamRunning ? new(Stop: true, Enabled: tabHolds || launchHolds) : new(Stop: false, Enabled: canStart);

    /// <summary>The status line's first part: what streams, and for whom.</summary>
    /// <param name="what">What the stream reads: "MyApp and its extensions", "all processes".</param>
    /// <param name="lines">Entries in the buffer.</param>
    public static string Status(bool tabHolds, bool streamRunning, string what, int lines) =>
        tabHolds ? $"Streaming {what}"
        : streamRunning ? $"Streaming {what} for the command line"
        : lines > 0 ? "Stopped" : "";
}
