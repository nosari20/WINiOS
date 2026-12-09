using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public sealed record ProcessResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Starts console programs without a window and streams or captures their output.</summary>
public static partial class ProcessRunner
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B[()][A-Z0-9]")]
    private static partial Regex AnsiRegex();

    public static string StripAnsi(string text) => AnsiRegex().Replace(text, string.Empty).Replace("\0", string.Empty);

    public static ProcessStartInfo CreateStartInfo(string file, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false), // no BOM in front of the first answer
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        psi.Environment["WSL_UTF8"] = "1";
        return psi;
    }

    /// <summary>Runs a program and returns its combined output. Cancels after the timeout.</summary>
    public static async Task<ProcessResult> CaptureAsync(string file, IEnumerable<string> args,
        TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));
        var output = new StringBuilder();
        var gate = new object();
        var code = await RunAsync(file, args, line => { lock (gate) output.AppendLine(line); }, cts.Token).ConfigureAwait(false);
        return new ProcessResult(code, output.ToString());
    }

    /// <summary>Runs a program, calling <paramref name="onLine"/> for every output line (any thread).
    /// Returns the exit code, or -1 when it could not start or was cancelled.</summary>
    public static async Task<int> RunAsync(string file, IEnumerable<string> args, Action<string> onLine,
        CancellationToken cancellationToken = default)
    {
        using var process = new Process { StartInfo = CreateStartInfo(file, args) };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            onLine($"Could not start {file}: {ex.Message}");
            return -1;
        }

        // Nothing is typed into these programs: closing stdin makes a prompt fail instead of hang.
        try { process.StandardInput.Close(); } catch { }

        var pumps = Task.WhenAll(Pump(process.StandardOutput, onLine), Pump(process.StandardError, onLine));
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await pumps.ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            try { await pumps.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch { }
            return -1;
        }
    }

    private static async Task Pump(StreamReader reader, Action<string> onLine)
    {
        try
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                onLine(StripAnsi(line));
        }
        catch (ObjectDisposedException) { }
        catch (IOException) { }
    }
}
