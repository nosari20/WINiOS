using System.Text;
using IosDevSetup.Services.Terminal;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalPumpTests
{
    private readonly List<(string Id, string Text)> _sent = [];

    private TerminalPump Make(int budget = 10, int watermark = 25) => new((id, text) => _sent.Add((id, text)), budget, watermark);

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

    [Fact]
    public void The_defaults_follow_the_ruling()
    {
        Assert.Equal(65536, TerminalPump.Budget);
        Assert.Equal(524288, TerminalPump.Watermark);
        Assert.True(TerminalPump.Watermark + TerminalPump.Budget < TerminalProtocol.MaxAckChars);
    }
}
