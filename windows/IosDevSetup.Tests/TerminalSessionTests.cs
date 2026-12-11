using IosDevSetup.Services.Terminal;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Xunit;

public class TerminalSessionTests : IDisposable
{
    static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    readonly string _dir = Path.Combine(Path.GetTempPath(), "term-test-" + Guid.NewGuid().ToString("N"));
    readonly ProcessJob _job = new();

    public TerminalSessionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _job.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    static bool Until(Func<bool> f, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(20); }
        return f();
    }

    (int code, string text) RunToEnd(string args)
    {
        var done = new ManualResetEventSlim();
        int code = -1;
        var sb = new StringBuilder();
        using var s = TerminalSession.Start(Cmd, args, _dir, 80, 24, _job);
        s.Exited += c => { code = c; done.Set(); };
        Assert.True(Until(() => { sb.Append(s.Output.Take()); return done.IsSet; }, 10000), "did not exit");
        // Output may arrive just after the exit; drain a little.
        Until(() => { sb.Append(s.Output.Take()); return sb.ToString().Contains("hello") || args != "/c echo hello"; }, 3000);
        return (code, sb.ToString());
    }

    [Fact]
    public void Session_prints_and_reports_exit_code_zero()
    {
        var (code, text) = RunToEnd("/c echo hello");
        Assert.Equal(0, code);
        Assert.Contains("hello", text);
    }

    [Fact]
    public void Session_reports_the_exit_code()
    {
        Assert.Equal(3, RunToEnd("/c exit 3").code);
    }

    [Fact]
    public void Resizing_a_live_session_works()
    {
        var s = TerminalSession.Start(Cmd, "/k", _dir, 80, 24, _job);
        try
        {
            s.Resize(120, 40);
        }
        finally { s.Dispose(); }
        Assert.True(Until(() => s.HasExited, 3000));
    }

    [Fact]
    public void Closing_a_session_ends_its_children()
    {
        var s = TerminalSession.Start(Cmd, "/c ping -n 30 127.0.0.1", _dir, 80, 24, _job);
        IReadOnlyList<int> ids = [];
        try
        {
            Assert.True(Until(() => { s.Output.Take(); ids = _job.ProcessIds(); return ids.Count >= 2; }, 10000), "no child started");
        }
        finally { s.Dispose(); }
        Assert.True(Until(() => ids.All(id => { try { using var p = Process.GetProcessById(id); return p.HasExited; } catch (ArgumentException) { return true; } }), 3000));
    }

    [Fact]
    public void Late_subscriber_still_gets_the_exit_code()
    {
        using var s = TerminalSession.Start(Cmd, "/c exit 3", _dir, 80, 24, _job);
        Assert.True(Until(() => s.HasExited, 10000), "did not exit");
        Assert.Equal(3, s.ExitCode);
        int? got = null;
        s.Exited += c => got = c;
        Assert.Equal(3, got);
    }

    [Fact]
    public void Dispose_inside_Exited_does_not_hang()
    {
        var done = new ManualResetEventSlim();
        var s = TerminalSession.Start(Cmd, "/c exit 0", _dir, 80, 24, _job);
        try
        {
            s.Exited += _ => { s.Dispose(); done.Set(); };
            Assert.True(done.Wait(10000), "Dispose inside the handler hung");
        }
        finally { s.Dispose(); }
        Assert.True(s.HasExited);
    }

    [Fact]
    public void Disposing_the_job_ends_its_processes()
    {
        var s = TerminalSession.Start(Cmd, "/k", _dir, 80, 24, _job);
        try
        {
            Assert.True(Until(() => _job.ProcessIds().Count >= 1, 10000), "no process");
            _job.Dispose();
            Assert.True(Until(() => s.HasExited, 3000), "kill-on-close did not end the shell");
        }
        finally { s.Dispose(); }
    }

    [Fact]
    public void Closing_a_session_ends_a_child_outside_its_console()
    {
        // "start" gives the child a console of its own, so closing the pseudo-console does not reach it.
        var s = TerminalSession.Start(Cmd, "/c start \"\" /min " + Cmd + " /k", _dir, 80, 24, _job);
        IReadOnlyList<int> ids = [];
        try
        {
            Assert.True(Until(() => s.HasExited, 10000), "outer shell did not exit");
            Assert.True(Until(() => (ids = _job.ProcessIds()).Count >= 1, 10000), "the child never showed up in the job");
        }
        finally { s.Dispose(); }
        Assert.True(Until(() => ids.All(id => { try { using var p = Process.GetProcessById(id); return p.HasExited; } catch (ArgumentException) { return true; } }), 3000));
    }

    /// <summary>Waits at most <paramref name="ms"/> for the task; true when it finished.</summary>
    static async Task<bool> Within(Task task, int ms) => await Task.WhenAny(task, Task.Delay(ms)) == task;

    [Fact]
    public async Task Write_returns_at_once_while_the_output_is_full()
    {
        // Nobody takes the output: once it is at its limit the reader stops, the console blocks on its output and
        // stops reading input, and a write bigger than the input pipe can't finish. Write must not wait for that
        // (the UI thread calls it, and only the UI thread drains the output).
        var s = TerminalSession.Start(Cmd, "/c for /l %i in (0,0,1) do @echo " + new string('x', 70), _dir, 80, 24, _job);
        Task? write = null;
        try
        {
            Assert.True(Until(() => !s.Output.WaitForRoom(TimeSpan.Zero), 10000), "the output never filled");
            write = Task.Run(() => s.Write(new string('y', 65536)));
            Assert.True(await Within(write, 1000), "Write blocked while the output was full");
        }
        finally
        {
            // Lets a write that did block finish, so the cleanup can't hang either.
            Until(() => { s.Output.Take(); return write == null || write.IsCompleted; }, 10000);
            await Within(Task.Run(s.Dispose), 10000);
        }
    }

    [Fact]
    public async Task Writes_reach_the_shell_in_order()
    {
        const string text = "abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var s = TerminalSession.Start(Cmd, "/q /k", _dir, 300, 24, _job);
        var sb = new StringBuilder();
        try
        {
            s.Write("echo ");
            foreach (var c in text) s.Write(c.ToString());
            s.Write("\r");
            Assert.True(Until(() => { sb.Append(s.Output.Take()); return sb.ToString().Contains(text); }, 10000),
                "the keystrokes did not arrive in order: " + sb);
        }
        finally { await Within(Task.Run(s.Dispose), 10000); }
    }

    [Fact]
    public async Task Dispose_does_not_wait_for_a_blocked_write()
    {
        // Same full output and blocked input pipe; closing the terminal must still end within its usual bounds.
        var s = TerminalSession.Start(Cmd, "/c for /l %i in (0,0,1) do @echo " + new string('x', 70), _dir, 80, 24, _job);
        Task? write = null, dispose = null;
        try
        {
            Assert.True(Until(() => !s.Output.WaitForRoom(TimeSpan.Zero), 10000), "the output never filled");
            write = Task.Run(() => s.Write(new string('y', 65536)));
            await Within(write, 1000);
            Thread.Sleep(200); // the 64 KB are now stuck in the full input pipe
            dispose = Task.Run(s.Dispose);
            Assert.True(await Within(dispose, 8000), "Dispose hung on the blocked write");
        }
        finally
        {
            // Frees whatever is still stuck, so the cleanup can't hang either.
            Until(() => { s.Output.Take(); return (write?.IsCompleted ?? true) && (dispose?.IsCompleted ?? true); }, 10000);
            if (dispose == null) await Within(Task.Run(s.Dispose), 10000);
        }
    }

    [Fact]
    public void Missing_program_throws()
    {
        Assert.Throws<Win32Exception>(() => TerminalSession.Start(@"C:\nope\none.exe", "", _dir, 80, 24, _job));
    }

    [Fact]
    public void Text_lines()
    {
        Assert.Equal("\r\n[exited with code 1]\r\n", TerminalText.ExitLine(1));
        Assert.Equal("[could not start: x]\r\n", TerminalText.StartFailedLine("x"));
        Assert.Equal("[display restarted]\r\n", TerminalText.DisplayRestartedLine);
    }
}
