using System.IO.Pipes;
using System.Text;
using Microsoft.UI.Dispatching;

namespace IosDevSetup.Services;

/// <summary>
/// The running app's end of <see cref="CommandChannel"/>: a second start brings this window forward
/// (or opens a folder in it), and "iOSDevSetup.exe build" runs Build here and gets its output.
/// Only the same user can connect; only the commands of <see cref="CommandChannel.Commands"/> run.
/// </summary>
public static class CommandServer
{
    private static CancellationTokenSource? _cts;

    public static void Start(MainWindow window)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var queue = DispatcherQueue.GetForCurrentThread();
        _ = Task.Run(() => ListenAsync(window, queue, _cts.Token));
    }

    public static void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private static async Task ListenAsync(MainWindow window, DispatcherQueue queue, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(CommandChannel.PipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (IOException)
            {
                return;  // another copy of the app owns the name
            }
            try
            {
                await pipe.WaitForConnectionAsync(ct);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                return;
            }
            _ = Task.Run(() => ServeAsync(pipe, window, queue, ct), ct);
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, MainWindow window, DispatcherQueue queue, CancellationToken ct)
    {
        await using var owned = pipe;
        var reader = new StreamReader(pipe, Encoding.UTF8);
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var gate = new object();
        void Send(string kind, string text)
        {
            lock (gate)
            {
                try { writer.WriteLine(kind + "\t" + text.Replace('\n', ' ').Replace('\r', ' ')); }
                catch (IOException) { }  // the client went away; the command goes on
                catch (ObjectDisposedException) { }
            }
        }

        string? request;
        try { request = await reader.ReadLineAsync(ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { return; }
        if (request == null) return;
        var parts = request.Split('\t');

        switch (parts[0])
        {
            case "activate":
                queue.TryEnqueue(window.BringToFront);
                return;
            case "open" when parts.Length >= 2 && Directory.Exists(parts[1]):
                queue.TryEnqueue(() => { window.BringToFront(); _ = window.OpenFromCommandLineAsync(parts[1], canAsk: true); });
                return;
            case "run" when parts.Length >= 4 && CommandChannel.Commands.Contains(parts[1]):
                break;
#if DEBUG
            // Checks of the built-in editor drive the page without the keyboard (Debug builds, IOSDEVSETUP_EDITOR_TEST=1).
            case "editor-eval" when parts.Length >= 2 && Environment.GetEnvironmentVariable("IOSDEVSETUP_EDITOR_TEST") == "1":
            {
                var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                queue.TryEnqueue(async () =>
                {
                    try { result.TrySetResult(await window.EvalInEditorAsync(parts[1])); }
                    catch (Exception ex) { result.TrySetResult("error: " + ex.Message); }
                });
                Send("L", await result.Task);
                Send("E", "0");
                return;
            }
            // Runs any window command (next-issue, focus-next-area...), as its shortcut would.
            case "editor-command" when parts.Length >= 2 && Environment.GetEnvironmentVariable("IOSDEVSETUP_EDITOR_TEST") == "1":
            {
                var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                queue.TryEnqueue(async () =>
                {
                    try { await window.RunCommandAsync(parts[1]); }
                    finally { ran.TrySetResult(); }
                });
                await ran.Task;
                Send("L", "ran " + parts[1]);
                Send("E", "0");
                return;
            }
            // Which area and element have the keyboard focus (F6 checks).
            case "editor-focused" when Environment.GetEnvironmentVariable("IOSDEVSETUP_EDITOR_TEST") == "1":
            {
                var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                queue.TryEnqueue(() => answer.TrySetResult(window.DescribeFocus()));
                Send("L", await answer.Task);
                Send("E", "0");
                return;
            }
            // Opens a file the way the Issues panel does (file, line, column), without the mouse.
            case "editor-open" when parts.Length >= 4 && Environment.GetEnvironmentVariable("IOSDEVSETUP_EDITOR_TEST") == "1":
            {
                var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                queue.TryEnqueue(() => opened.TrySetResult(
                    EditorLauncher.OpenFile(parts[1], int.TryParse(parts[2], out var l) ? l : 0, int.TryParse(parts[3], out var c) ? c : 0)));
                Send("L", await opened.Task ? "opened" : "not opened");
                Send("E", "0");
                return;
            }
#endif
            default:
                Send("L", "Unknown request.");
                Send("E", "2");
                return;
        }

        var (command, folder, wait) = (parts[1], parts[2], parts[3] == "1");
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? last = null;
        void OnLine(string line)
        {
            last = line;
            Send("L", line);
        }
        queue.TryEnqueue(async () =>
        {
            var build = BuildService.Current;
            try
            {
                if (build.IsRunning && command != "stop")
                {
                    Send("L", $"iOS Dev Setup is busy ({build.Command}). Stop it there, or run {command} when it ends.");
                    done.TrySetResult(4);
                    return;
                }
                if (await window.OpenFromCommandLineAsync(folder) is { } problem)
                {
                    Send("L", problem);
                    done.TrySetResult(2);
                    return;
                }
                build.Line += OnLine;
                var finishes = build.Finishes;
                // Notices (why it didn't run) come back as output lines; no dialog waits for an answer.
                var task = window.RunFromCommandLineAsync(command, OnLine);
                if (!wait) { done.TrySetResult(0); await task; return; }
                await task;
                var ran = build.Finishes != finishes;
                // The result, unless its notice just said it.
                if (ran && build.ResultTitle is { } title && title + (build.ResultMessage is { } m ? ": " + m : "") is var result && result != last)
                    Send("L", result);
                done.TrySetResult(CommandChannel.ExitCode(command, ran, build.Phase == BuildPhase.Succeeded));
            }
            catch (Exception ex)
            {
                Send("L", ex.Message);
                done.TrySetResult(1);
            }
            finally
            {
                build.Line -= OnLine;
            }
        });
        var code = await done.Task;
        Send("E", code.ToString());
    }
}
