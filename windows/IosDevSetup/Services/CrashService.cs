using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// The device's crash reports, copied into the data folder's crashes folder, and the app's frames looked up in
/// the last build by lldb in WSL. The Crashes tab and the crashes command share it.
/// </summary>
public static partial class CrashService
{
    /// <summary>Where the reports are copied: a folder per app (and "all").</summary>
    public static string Root => Path.Combine(AppSettings.DataDir, "crashes");

    // One copy at a time: the tab and the command line write into the same folders.
    private static readonly SemaphoreSlim PullGate = new(1, 1);

    /// <summary>Copies the device's new reports of <paramref name="product"/> (every report with null) into
    /// <see cref="Root"/>. False when the copy failed (<paramref name="log"/> got why).</summary>
    public static async Task<bool> PullAsync(string? product, Action<string> log)
    {
        var folder = Path.Combine(Root, product != null && SafeNameRegex().IsMatch(product) ? product : "all");
        var match = product != null ? "^" + Regex.Escape(product) + "[-.]" : null;
        await PullGate.WaitAsync();
        try { return await Actions.PullCrashesAsync(folder, match, log); }
        finally { PullGate.Release(); }
    }

    /// <summary>The report file is <paramref name="product"/>'s ("MyApp-2026-12-10-085659.ips", "MyApp.cpu_resource-...").</summary>
    public static bool IsReportOf(string fileName, string product) =>
        fileName.StartsWith(product + "-", StringComparison.Ordinal) || fileName.StartsWith(product + ".", StringComparison.Ordinal);

    /// <summary>The copied reports of <paramref name="product"/> (every report with null), each file name once (the
    /// same report may be in the app's folder and in "all"), newest first.</summary>
    public static IEnumerable<FileInfo> ReportFiles(string? product)
    {
        if (!Directory.Exists(Root)) return [];
        return new DirectoryInfo(Root).EnumerateFiles("*.ips", SearchOption.AllDirectories)
            .Where(f => product == null || IsReportOf(f.Name, product))
            .GroupBy(f => f.Name).Select(g => g.First())
            .OrderByDescending(f => f.LastWriteTimeUtc);
    }

    /// <summary>The last build's executable of <paramref name="image"/> in <paramref name="project"/>
    /// (<c>xtool\&lt;image&gt;.app\&lt;image&gt;</c>); null when there's none.</summary>
    public static string? FindBinary(string? project, string? image)
    {
        if (project == null || image == null || !SafeNameRegex().IsMatch(image)) return null;
        var path = Path.Combine(project, "xtool", image + ".app", image);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Looks up the <paramref name="frames"/> of <paramref name="binary"/> with lldb in WSL and sets their symbol,
    /// file and line (<see cref="CrashSymbolicator"/>). Returns how many changed and, when none did, why (a wrong
    /// build, a missing binary...) when lldb said; Ran is false when there was nothing to look up.
    /// </summary>
    public static async Task<(bool Ran, int Found, string? Problem)> SymbolicateAsync(string binary, IList<CrashFrame> frames)
    {
        var command = CrashSymbolicator.BuildLldbCommand(Wsl.ToWslPath(binary), frames);
        if (command == null) return (false, 0, null);
        var output = new StringBuilder();
        await Wsl.RunAsync(AppState.Current.Settings.Distro, command, line => { lock (output) output.AppendLine(line); });
        string text;
        lock (output) text = output.ToString();
        var found = CrashSymbolicator.ApplyLldbOutput(text, frames);
        return (true, found, found == 0 ? CrashSymbolicator.DescribeLldbError(text) : null);
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex SafeNameRegex();
}
