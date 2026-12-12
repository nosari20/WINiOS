using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class GuardedTests
{
    [Fact]
    public void Run_reports_the_exception_instead_of_throwing()
    {
        var seen = new List<Exception>();
        var thrown = new InvalidOperationException("boom");

        Guarded.Run(() => throw thrown, seen.Add);

        Assert.Same(thrown, Assert.Single(seen));
    }

    [Fact]
    public void Run_runs_the_body_and_reports_nothing_when_it_succeeds()
    {
        var seen = new List<Exception>();
        var ran = false;

        Guarded.Run(() => ran = true, seen.Add);

        Assert.True(ran);
        Assert.Empty(seen);
    }

    [Fact]
    public void Run_survives_a_report_that_throws()
    {
        Guarded.Run(() => throw new InvalidOperationException("boom"), _ => throw new IOException("disk"));
    }

    [Fact]
    public void Run_without_a_report_uses_the_shared_one()
    {
        var seen = new List<Exception>();
        var before = Guarded.Report;
        try
        {
            Guarded.Report = seen.Add;
            Guarded.Run(() => throw new InvalidOperationException("boom"));
        }
        finally { Guarded.Report = before; }

        Assert.Single(seen);
    }

    [Fact]
    public async Task RunAsync_reports_an_exception_thrown_after_an_await()
    {
        var seen = new List<Exception>();

        await Guarded.RunAsync(async () => { await Task.Yield(); throw new InvalidOperationException("boom"); }, seen.Add);

        Assert.IsType<InvalidOperationException>(Assert.Single(seen));
    }

    [Fact]
    public async Task RunAsync_reports_an_exception_thrown_before_the_first_await()
    {
        var seen = new List<Exception>();

        await Guarded.RunAsync(() => throw new InvalidOperationException("boom"), seen.Add);

        Assert.Single(seen);
    }

    [Fact]
    public async Task Once_ended_nothing_runs_anymore()
    {
        var ran = 0;
        try
        {
            Guarded.Ended = true;
            Guarded.Run(() => ran++);
            await Guarded.RunAsync(() => { ran++; return Task.CompletedTask; });
        }
        finally { Guarded.Ended = false; }

        Assert.Equal(0, ran);
    }
}
