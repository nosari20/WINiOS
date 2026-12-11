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
