using System.IO.Pipes;
using System.Text;
using Microsoft.UI.Dispatching;

namespace IosDevSetup.Services;

/// <summary>
/// The running app's end of <see cref="CommandChannel"/>: a second start brings this window forward
/// (or opens a folder in it), and "iOSDevSetup.exe build" runs Build here and gets its output.
/// Only the same user can connect; only the commands of <see cref="CommandSpecs.All"/> run.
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
        // Lines are queued and written by one task: the UI thread and the device log's reader never wait
        // for a client that stopped reading. Too far behind, the connection ends (as if the client went away).
        var lines = new LineQueue(new StreamWriter(pipe, new UTF8Encoding(false)) { NewLine = "\n" });
        try { await ServeCoreAsync(pipe, lines, window, queue, ct); }
        finally { await lines.CompleteAsync(); }   // the answer's last lines, then the E line, are written before the pipe closes
    }

    private static async Task ServeCoreAsync(NamedPipeServerStream pipe, LineQueue lines, MainWindow window, DispatcherQueue queue, CancellationToken ct)
    {
        var reader = new StreamReader(pipe, Encoding.UTF8);
        // The client went away (killed, say, or too far behind): a console follow detaches; any other command
        // goes on. Not disposed: a --no-wait command may outlive this connection.
        var clientGone = new CancellationTokenSource();
        void Gone() => clientGone.Cancel();
        _ = lines.Ended.ContinueWith(_ => Gone(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        void Send(string kind, string text) => lines.Send(kind + "\t" + text.Replace('\n', ' ').Replace('\r', ' '));

        string? request;
        try { request = await reader.ReadLineAsync(ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { return; }
        if (request == null) return;
        var parts = request.Split('\t');
        AgentRequest? agent = null;

        switch (parts[0])
        {
            case "activate":
                queue.TryEnqueue(window.BringToFront);
                return;
            case "open" when parts.Length >= 2 && Directory.Exists(parts[1]):
                queue.TryEnqueue(() => { window.BringToFront(); _ = window.OpenFromCommandLineAsync(parts[1], canAsk: true); });
                return;
            case "agent" when parts.Length >= 2 && AgentRequest.FromJson(request["agent\t".Length..]) is { } parsed && CommandSpecs.All.ContainsKey(parsed.Command):
                agent = parsed;
                break;
            // An older iOSDevSetup.exe driving this window.
            case "run" when parts.Length >= 4 && CommandSpecs.All.ContainsKey(parts[1]):
                agent = new AgentRequest(parts[1], parts[2], WslPaths: false, Wait: parts[3] == "1", [], new Dictionary<string, IReadOnlyList<string>>());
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
                Send("L", CommandChannel.UnknownRequest);
                Send("E", "2");
                return;
        }

        var command = agent!;
        var spec = CommandSpecs.All[command.Command];
        // The client sends nothing after its request: the read ends when it goes away (or the answer is sent).
        _ = WatchClientAsync();
        async Task WatchClientAsync()
        {
            try { while (await reader.ReadLineAsync(ct) != null) { } }
            catch (Exception) { }   // broken, closed or disposed (the answer sent): all mean the same here
            Gone();
        }
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.TryEnqueue(async () =>
        {
            try
            {
                var build = BuildService.Current;
                if (CommandSpecs.BusyWith(spec, build.IsRunning ? build.Command ?? "a command" : null, window.IsCreating) is { } busy)
                {
                    Send("L", $"iOS Dev Setup is busy ({busy}). Stop it there, or run {spec.Name} when it ends.");
                    done.TrySetResult(4);
                    return;
                }
                // The client always sends the project; without one, the window's open project is used.
                if (spec.OpensProject && command.Project is { } folder && await window.OpenFromCommandLineAsync(folder) is { } problem)
                {
                    Send("L", problem);
                    done.TrySetResult(2);
                    return;
                }
                // --no-wait: the connection closes once the answer is sent, and the command goes on.
                var task = window.RunAgentCommandAsync(command, line => Send("L", line), CommandChannel.CommandToken(command.Wait, clientGone.Token));
                // A refusal checked before the command started (bad --managed-config: 2) has already ended the task.
                if (!command.Wait) { done.TrySetResult(CommandChannel.NoWaitExitCode(task.IsCompletedSuccessfully ? task.Result : null)); await task; return; }
                done.TrySetResult(await task);
            }
            catch (Exception ex)
            {
                Send("L", ex.Message);
                done.TrySetResult(1);
            }
        });
        // The connection ended (the client too far behind, or gone): no answer to send; the command goes on.
        if (await Task.WhenAny(done.Task, lines.Ended) == done.Task)
            Send("E", (await done.Task).ToString());
    }
}
