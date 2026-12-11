using System.ComponentModel;
using IosDevSetup.Services;
using IosDevSetup.Services.Terminal;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalSessionsTests
{
    private static TerminalSessions Make(Func<TerminalKind, TerminalSession?>? starter = null) =>
        new(a => a(), starter ?? (_ => null));

    [Fact]
    public void Names_count_per_kind()
    {
        Assert.Equal("PowerShell 1", TerminalSessions.NameFor(TerminalKind.PowerShell, 1));
        Assert.Equal("bash 2", TerminalSessions.NameFor(TerminalKind.Bash, 2));
    }

    [Fact]
    public void Numbers_keep_counting_after_a_close()
    {
        var s = Make();
        var first = s.Open(TerminalKind.PowerShell);
        var second = s.Open(TerminalKind.PowerShell);
        s.Close(first.Id);
        var third = s.Open(TerminalKind.PowerShell);
        var bash = s.Open(TerminalKind.Bash);
        Assert.Equal(["PowerShell 1", "PowerShell 2", "PowerShell 3"], new[] { first.Name, second.Name, third.Name });
        Assert.Equal("bash 1", bash.Name);
        Assert.Equal([second.Id, third.Id, bash.Id], s.Tabs.Select(t => t.Id));
        Assert.Equal(4, new[] { first.Id, second.Id, third.Id, bash.Id }.Distinct().Count());
    }

    [Fact]
    public void Exit_zero_removes_the_tab_other_codes_keep_it()
    {
        var s = Make();
        var removed = new List<string>();
        var changed = new List<string>();
        s.Removed += t => removed.Add(t.Id);
        s.Changed += t => changed.Add(t.Id);
        var a = s.Open(TerminalKind.PowerShell);
        var b = s.Open(TerminalKind.Bash);

        s.OnExited(a, 0);
        Assert.Equal([a.Id], removed);
        Assert.Equal([b.Id], s.Tabs.Select(t => t.Id));

        s.OnExited(b, 2);
        Assert.Equal(2, b.ExitCode);
        Assert.Equal([b.Id], changed);
        Assert.Single(s.Tabs);

        s.OnExited(b, -1073741510);
        Assert.Equal(-1073741510, b.ExitCode);
    }

    [Fact]
    public void Exit_of_a_closed_tab_is_ignored()
    {
        var s = Make();
        var removed = 0;
        var changed = 0;
        s.Removed += _ => removed++;
        s.Changed += _ => changed++;
        var t = s.Open(TerminalKind.Bash);
        s.Close(t.Id);
        Assert.Equal(1, removed);
        s.OnExited(t, 1);
        s.OnExited(t, 0);
        Assert.Equal(1, removed);
        Assert.Equal(0, changed);
        Assert.Null(t.ExitCode);
    }

    [Fact]
    public void Start_failure_keeps_a_tab_with_the_error()
    {
        var s = Make(_ => throw new Win32Exception("not found"));
        TerminalTab? added = null;
        s.Added += t => added = t;
        var tab = s.Open(TerminalKind.Bash);
        Assert.Equal("not found", tab.StartError);
        Assert.Null(tab.Session);
        Assert.Same(tab, added);
        Assert.Single(s.Tabs);
    }

    [Fact]
    public void CloseAll_removes_every_tab()
    {
        var s = Make();
        var removed = 0;
        s.Removed += _ => removed++;
        s.Open(TerminalKind.Bash);
        s.Open(TerminalKind.PowerShell);
        s.CloseAll();
        Assert.Empty(s.Tabs);
        Assert.Equal(2, removed);
    }

    [Fact]
    public void Added_is_raised_with_the_tab_in_the_list()
    {
        var s = Make();
        var seen = -1;
        s.Added += _ => seen = s.Tabs.Count;
        s.Open(TerminalKind.PowerShell);
        Assert.Equal(1, seen);
    }
}
