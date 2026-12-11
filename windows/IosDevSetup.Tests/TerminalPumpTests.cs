using System.Text;
using IosDevSetup.Services.Terminal;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalPumpTests
{
    private readonly List<(string Id, string Text)> _sent = [];

    private TerminalPump Make(int budget = 10, int watermark = 25, Action? wake = null) => new((id, text) => _sent.Add((id, text)), wake, budget, watermark);

    private static TerminalOutput Output(string text)
    {
        var o = new TerminalOutput();
        o.Append(Encoding.UTF8.GetBytes(text));
        return o;
    }

    private int Sent(string id) => _sent.Where(s => s.Id == id).Sum(s => s.Text.Length);

    private string SentText(string id) => string.Concat(_sent.Where(s => s.Id == id).Select(s => s.Text));

    [Fact]
    public void Each_drain_sends_at_most_the_budget_per_terminal()
    {
        var pump = Make(budget: 10, watermark: 1000);
        pump.Add("t1", Output(new string('a', 25)));
        pump.Add("t2", Output(new string('b', 4)));
        pump.Drain();
        Assert.Equal(10, Sent("t1"));
        Assert.Equal(4, Sent("t2"));
        pump.Drain();
        pump.Drain();
        Assert.Equal(new string('a', 25), SentText("t1"));
    }

    [Fact]
    public void A_removed_terminal_is_not_drained()
    {
        var pump = Make();
        pump.Add("t1", Output("abc"));
        pump.Remove("t1");
        pump.Drain();
        Assert.Empty(_sent);
    }

    [Fact]
    public void Nothing_more_is_sent_while_the_page_holds_the_watermark()
    {
        var pump = Make(budget: 10, watermark: 25);
        pump.Add("t1", Output(new string('a', 100)));
        for (var i = 0; i < 5; i++) pump.Drain();
        Assert.Equal(25, Sent("t1"));     // 10 + 10 + 5, then nothing
        pump.Acked("t1", 10);
        pump.Drain();
        Assert.Equal(35, Sent("t1"));
        pump.Drain();
        Assert.Equal(35, Sent("t1"));
    }

    [Fact]
    public void A_blocked_terminal_does_not_hold_up_the_others()
    {
        var pump = Make(budget: 10, watermark: 10);
        pump.Add("t1", Output(new string('a', 100)));
        var t2 = Output("");
        pump.Add("t2", t2);
        pump.Drain();
        pump.Drain();
        Assert.Equal(10, Sent("t1"));
        t2.Append(Encoding.UTF8.GetBytes("xyz"));
        pump.Drain();
        Assert.Equal("xyz", SentText("t2"));
    }

    [Fact]
    public void A_new_page_holds_nothing()
    {
        var pump = Make(budget: 10, watermark: 20);
        pump.Add("t1", Output(new string('a', 100)));
        for (var i = 0; i < 3; i++) pump.Drain();
        Assert.Equal(20, Sent("t1"));
        pump.Reset();                    // the page was loaded again: what the old one held is gone
        pump.Drain();
        Assert.Equal(30, Sent("t1"));
    }

    [Fact]
    public void An_ack_for_more_than_was_sent_opens_no_extra_room()
    {
        var pump = Make(budget: 10, watermark: 20);
        pump.Add("t1", Output(new string('a', 100)));
        pump.Drain();
        pump.Acked("t1", 1000);
        for (var i = 0; i < 5; i++) pump.Drain();
        Assert.Equal(30, Sent("t1"));    // 10 acknowledged, then up to the watermark again
    }

    [Fact]
    public void Acks_for_unknown_or_closed_terminals_are_ignored()
    {
        var pump = Make();
        pump.Add("t1", Output(new string('a', 5)));
        pump.Acked("nope", 100);
        pump.Remove("t1");
        pump.Acked("t1", 100);
        pump.Drain();
        Assert.Empty(_sent);
    }

    [Fact]
    public void Everything_left_goes_out_at_the_end_and_still_counts()
    {
        // The shell ended: the rest of its output goes before the exit line whatever the page holds (it's bounded:
        // the reader is done), but it is counted, so later output waits for the page to catch up.
        var pump = Make(budget: 10, watermark: 25);
        var o = Output(new string('a', 40));
        pump.Add("t1", o);
        pump.DrainAll("t1");
        Assert.Equal(40, Sent("t1"));
        Assert.All(_sent, s => Assert.True(s.Text.Length <= 10));
        o.Append(Encoding.UTF8.GetBytes("more"));
        pump.Drain();
        Assert.Equal(40, Sent("t1"));
        pump.Acked("t1", 40);
        pump.Drain();
        Assert.Equal(44, Sent("t1"));
    }

    // ------------------------------------------------------------------ waking up for new output (echo latency)

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Output_wakes_an_idle_pump_at_once()
    {
        var wakes = 0;
        var pump = Make(wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        Assert.Equal(0, wakes);
        o.Append(Bytes("x"));            // an echo: drained now, not on the next timer tick
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void A_burst_of_output_wakes_once_until_the_pump_goes_idle_again()
    {
        var wakes = 0;
        var pump = Make(budget: 1000, watermark: 1000, wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        for (var i = 0; i < 50; i++) o.Append(Bytes("ab"));
        Assert.Equal(1, wakes);
        Assert.False(pump.Drain());      // all sent: idle
        Assert.Equal(100, Sent("t1"));
        o.Append(Bytes("c"));
        Assert.Equal(2, wakes);
    }

    [Fact]
    public void Drain_says_when_output_is_left_for_the_next_tick()
    {
        var wakes = 0;
        var pump = Make(budget: 10, watermark: 1000, wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        o.Append(Bytes(new string('a', 25)));
        Assert.True(pump.Drain());
        o.Append(Bytes("b"));            // the timer is running: no wake needed
        Assert.True(pump.Drain());
        Assert.False(pump.Drain());
        Assert.Equal(26, Sent("t1"));
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void Output_that_comes_in_during_a_drain_keeps_the_pump_going()
    {
        var wakes = 0;
        TerminalOutput o = new();
        var once = true;
        var pump = new TerminalPump((id, text) =>
        {
            _sent.Add((id, text));
            if (once) { once = false; o.Append(Bytes("more")); }
        }, () => wakes++, budget: 5, watermark: 1000);
        pump.Add("t1", o);
        o.Append(Bytes("12345"));
        Assert.Equal(1, wakes);
        Assert.True(pump.Drain());       // "more" arrived while the pump was busy: nobody was woken for it
        Assert.False(pump.Drain());
        Assert.Equal("12345more", SentText("t1"));
    }

    [Fact]
    public void A_terminal_held_back_by_the_page_lets_the_pump_idle_and_its_ack_wakes_it()
    {
        var wakes = 0;
        var pump = Make(budget: 10, watermark: 10, wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        o.Append(Bytes(new string('a', 30)));
        Assert.False(pump.Drain());      // 10 sent, then the page is full: nothing to do until it acknowledges
        Assert.Equal(1, wakes);
        pump.Acked("t1", 4);
        Assert.Equal(2, wakes);
        Assert.False(pump.Drain());
        Assert.Equal(14, Sent("t1"));
    }

    [Fact]
    public void An_ack_with_nothing_left_to_send_wakes_nobody()
    {
        var wakes = 0;
        var pump = Make(wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        o.Append(Bytes("abc"));
        Assert.False(pump.Drain());
        pump.Acked("t1", 3);
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void Output_already_there_when_a_terminal_is_added_is_seen()
    {
        var wakes = 0;
        var pump = Make(wake: () => wakes++);
        var o = Output("early");         // the shell printed before the view subscribed
        pump.Add("t1", o);
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void Held_output_wakes_nobody_until_the_next_drain()
    {
        var wakes = 0;
        var pump = Make(wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        pump.Hold();                     // the page isn't up: the view drains when it is
        o.Append(Bytes("x"));
        Assert.Equal(0, wakes);
        Assert.False(pump.Drain());
        o.Append(Bytes("y"));
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void A_removed_terminal_wakes_nobody()
    {
        var wakes = 0;
        var pump = Make(wake: () => wakes++);
        var o = new TerminalOutput();
        pump.Add("t1", o);
        pump.Remove("t1");
        o.Append(Bytes("x"));
        Assert.Equal(0, wakes);
    }

    [Fact]
    public void A_failing_wake_never_reaches_the_reader_thread()
    {
        var pump = Make(wake: () => throw new InvalidOperationException("dispatcher gone"));
        var o = new TerminalOutput();
        pump.Add("t1", o);
        o.Append(Bytes("x"));            // would end the reader thread (and the app) if it threw
    }

    [Fact]
    public async Task No_output_is_left_behind_by_a_reader_racing_the_pump()
    {
        // A reader thread appends while a stand-in UI thread runs the posted wakes and drains until idle, like the
        // view does with its dispatcher and timer. A lost wake-up leaves output pending with nobody to drain it.
        const int Count = 20000;
        var posted = new System.Collections.Concurrent.BlockingCollection<int>();
        var pump = Make(budget: 7, watermark: int.MaxValue, wake: () => posted.Add(0));
        var o = new TerminalOutput();
        var ui = Task.Run(() =>
        {
            pump.Add("t1", o);
            while (posted.TryTake(out _, 5000))
                while (pump.Drain()) { }  // the timer: drain again while output is left
        });
        var reader = Task.Run(() =>
        {
            for (var i = 0; i < Count; i++)
            {
                o.Append(Bytes("z"));
                if (i % 64 == 0) Thread.Sleep(0);
            }
        });
        await reader;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && o.Pending > 0) await Task.Delay(10);
        Assert.Equal(0, o.Pending);
        posted.CompleteAdding();
        await Task.WhenAny(ui, Task.Delay(10000));
        Assert.True(ui.IsCompleted);
        Assert.Equal(Count, Sent("t1"));
    }

    [Fact]
    public void The_defaults_follow_the_ruling()
    {
        Assert.Equal(65536, TerminalPump.Budget);
        Assert.Equal(524288, TerminalPump.Watermark);
        Assert.True(TerminalPump.Watermark + TerminalPump.Budget < TerminalProtocol.MaxAckChars);
    }
}
