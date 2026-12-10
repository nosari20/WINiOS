namespace IosDevSetup.Services;

/// <summary>
/// The Output panel's channels. Anything can write to a channel from any thread; the window connects
/// each channel to its console when it starts.
/// </summary>
public static class Output
{
    public const string Build = "Build";
    public const string Device = "Device";
    public const string General = "Apple ID and tools";
    public const string Environment = "Environment";
    public const string Screen = "Screen";

    public static readonly string[] Channels = [Build, Device, General, Environment, Screen];

    private static readonly Dictionary<string, Action<string>> Sinks = [];

    /// <summary>A log delegate for a channel.</summary>
    public static Action<string> To(string channel) => line =>
    {
        if (Sinks.TryGetValue(channel, out var sink)) sink(line);
    };

    public static void Attach(string channel, Action<string> sink) => Sinks[channel] = sink;

    /// <summary>Brings a channel to the front of the Output panel (set by the window).</summary>
    public static Action<string>? Reveal { get; set; }
}
