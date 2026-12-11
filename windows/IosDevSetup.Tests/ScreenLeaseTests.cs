using IosDevSetup.Services.Screen;
using Xunit;

namespace IosDevSetup.Tests;

public class ScreenLeaseTests
{
    private sealed class Rig
    {
        public readonly List<CancellationToken> Tokens = new();
        public readonly List<TaskCompletionSource> Runs = new();
        public readonly List<TaskCompletionSource> Delays = new();
        public readonly ScreenLease Lease;

        public Rig()
        {
            Lease = new ScreenLease(
                token =>
                {
                    var tcs = new TaskCompletionSource();
                    Tokens.Add(token);
                    Runs.Add(tcs);
                    return tcs.Task;
                },
                TimeSpan.FromSeconds(15),
                (_, _) =>
                {
                    var tcs = new TaskCompletionSource();
                    Delays.Add(tcs);
                    return tcs.Task;
                });
        }
    }

    [Fact]
    public void First_acquire_starts_second_does_not()
    {
        var rig = new Rig();
        using var a = rig.Lease.Acquire();
        using var b = rig.Lease.Acquire();
        Assert.Single(rig.Tokens);
        Assert.Equal(2, rig.Lease.Holders);
        Assert.True(rig.Lease.Running);
    }

    [Fact]
    public void Last_release_stops_after_the_linger()
    {
        var rig = new Rig();
        var a = rig.Lease.Acquire();
        var b = rig.Lease.Acquire();
        a.Dispose();
        Assert.Empty(rig.Delays);
        b.Dispose();
        Assert.Single(rig.Delays);
        Assert.False(rig.Tokens[0].IsCancellationRequested);
        rig.Delays[0].SetResult();
        Assert.True(rig.Tokens[0].IsCancellationRequested);
        Assert.False(rig.Lease.Running);
    }

    [Fact]
    public void Acquire_during_the_linger_keeps_it_running()
    {
        var rig = new Rig();
        rig.Lease.Acquire().Dispose();
        using var again = rig.Lease.Acquire();
        rig.Delays[0].SetResult();
        Assert.False(rig.Tokens[0].IsCancellationRequested);
        Assert.Single(rig.Tokens);
        Assert.True(rig.Lease.Running);
    }

    [Fact]
    public void An_abandoned_linger_does_not_stop_a_later_hold()
    {
        var rig = new Rig();
        rig.Lease.Acquire().Dispose();
        var again = rig.Lease.Acquire();
        Assert.True(rig.Delays.Count == 1);
        again.Dispose();
        rig.Delays[0].SetResult();
        Assert.False(rig.Tokens[0].IsCancellationRequested);
        rig.Delays[1].SetResult();
        Assert.True(rig.Tokens[0].IsCancellationRequested);
    }

    [Fact]
    public void Restart_runs_again_only_when_held()
    {
        var rig = new Rig();
        rig.Lease.Restart();
        Assert.Empty(rig.Tokens);

        var hold = rig.Lease.Acquire();
        rig.Lease.Restart();
        Assert.Equal(2, rig.Tokens.Count);
        Assert.True(rig.Tokens[0].IsCancellationRequested);
        Assert.False(rig.Tokens[1].IsCancellationRequested);
        Assert.True(rig.Lease.Running);

        // The old run ending late must not mark the new one as stopped.
        rig.Runs[0].SetResult();
        Assert.True(rig.Lease.Running);
        hold.Dispose();
    }

    [Fact]
    public void A_run_that_ends_by_itself_starts_on_next_acquire()
    {
        var rig = new Rig();
        using var a = rig.Lease.Acquire();
        rig.Runs[0].SetResult();
        Assert.False(rig.Lease.Running);
        using var b = rig.Lease.Acquire();
        Assert.Equal(2, rig.Tokens.Count);
        Assert.True(rig.Lease.Running);
    }

    [Fact]
    public void A_faulted_run_is_not_running_and_does_not_throw()
    {
        var rig = new Rig();
        using var a = rig.Lease.Acquire();
        rig.Runs[0].SetException(new InvalidOperationException("boom"));
        Assert.False(rig.Lease.Running);
    }

    [Fact]
    public void Disposing_twice_releases_once()
    {
        var rig = new Rig();
        var a = rig.Lease.Acquire();
        var b = rig.Lease.Acquire();
        a.Dispose();
        a.Dispose();
        Assert.Equal(1, rig.Lease.Holders);
        Assert.Empty(rig.Delays);
        b.Dispose();
        Assert.Equal(0, rig.Lease.Holders);
    }

    [Fact]
    public void Restart_during_the_linger_stops_it()
    {
        var rig = new Rig();
        rig.Lease.Acquire().Dispose();
        rig.Lease.Restart();
        Assert.True(rig.Tokens[0].IsCancellationRequested);
        Assert.False(rig.Lease.Running);
        Assert.Single(rig.Tokens);
        using var again = rig.Lease.Acquire();
        Assert.Equal(2, rig.Tokens.Count);
    }

    [Fact]
    public void StopNow_stops_at_once()
    {
        var rig = new Rig();
        using var hold = rig.Lease.Acquire();
        rig.Lease.StopNow();
        Assert.True(rig.Tokens[0].IsCancellationRequested);
        Assert.False(rig.Lease.Running);
        Assert.Equal(1, rig.Lease.Holders);
        using var again = rig.Lease.Acquire();
        Assert.Equal(2, rig.Tokens.Count);
        Assert.True(rig.Lease.Running);
    }

    [Fact]
    public void Acquire_after_shutdown_never_starts_a_run()
    {
        var rig = new Rig();
        rig.Lease.Shutdown();
        using var hold = rig.Lease.Acquire();
        Assert.Empty(rig.Tokens);
        Assert.False(rig.Lease.Running);
        Assert.Equal(1, rig.Lease.Holders);
    }

    [Fact]
    public void Restart_after_shutdown_never_starts_a_run()
    {
        var rig = new Rig();
        using var hold = rig.Lease.Acquire();
        rig.Lease.Shutdown();
        Assert.True(rig.Tokens[0].IsCancellationRequested);
        rig.Lease.Restart();
        Assert.Single(rig.Tokens);
        Assert.False(rig.Lease.Running);
    }

    [Fact]
    public void A_hold_released_after_shutdown_does_not_linger()
    {
        var rig = new Rig();
        var hold = rig.Lease.Acquire();
        rig.Lease.Shutdown();
        hold.Dispose();
        Assert.Empty(rig.Delays);
    }

    [Fact]
    public void StopNow_cancels_a_pending_linger()
    {
        var rig = new Rig();
        rig.Lease.Acquire().Dispose();
        rig.Lease.StopNow();
        using var again = rig.Lease.Acquire();
        rig.Delays[0].SetResult();
        Assert.False(rig.Tokens[1].IsCancellationRequested);
        Assert.True(rig.Lease.Running);
    }

    [Fact]
    public void A_throwing_cancellation_callback_does_not_break_restart_or_linger()
    {
        var rig = new Rig();
        var hold = rig.Lease.Acquire();
        rig.Tokens[0].Register(() => throw new InvalidOperationException());
        rig.Lease.Restart();
        Assert.Equal(2, rig.Tokens.Count);
        Assert.True(rig.Lease.Running);

        rig.Tokens[1].Register(() => throw new InvalidOperationException());
        hold.Dispose();
        rig.Delays[0].SetResult();
        Assert.True(rig.Tokens[1].IsCancellationRequested);
        Assert.False(rig.Lease.Running);
    }

    // The callback hands the lease to another thread and waits for it: if the cancelling thread still held
    // the lease's lock, that thread would block and the wait would time out.
    private static bool CancelCallbackCanUseLeaseFromAnotherThread(Action<ScreenLease> act, bool held)
    {
        ScreenLease? lease = null;
        var worked = false;
        lease = new ScreenLease(
            token =>
            {
                token.Register(() =>
                {
                    var t = Task.Run(() => _ = lease!.Holders);
                    worked = t.Wait(TimeSpan.FromSeconds(5));
                });
                return new TaskCompletionSource().Task;
            },
            TimeSpan.FromSeconds(15),
            (_, _) => new TaskCompletionSource().Task);
        var hold = lease.Acquire();
        if (!held) hold.Dispose();
        act(lease);
        return worked;
    }

    [Fact]
    public void Restart_while_unheld_cancels_outside_the_lock()
        => Assert.True(CancelCallbackCanUseLeaseFromAnotherThread(l => l.Restart(), held: false));

    [Fact]
    public void StopNow_cancels_outside_the_lock()
        => Assert.True(CancelCallbackCanUseLeaseFromAnotherThread(l => l.StopNow(), held: true));
}
