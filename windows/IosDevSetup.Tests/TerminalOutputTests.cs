using IosDevSetup.Services.Terminal;
using System.Text;
using Xunit;

public class TerminalOutputTests
{
    [Fact]
    public void Output_keeps_a_character_split_across_reads()
    {
        var o = new TerminalOutput();
        var e = Encoding.UTF8.GetBytes("é");
        var p = Encoding.UTF8.GetBytes("🙂");
        o.Append(e.AsSpan(0, 1));
        o.Append(e.AsSpan(1));
        o.Append(p.AsSpan(0, 1));
        o.Append(p.AsSpan(1));
        Assert.Equal("é🙂", o.Take());
    }

    [Fact]
    public void Output_never_ends_a_slice_inside_a_surrogate_pair()
    {
        var o = new TerminalOutput();
        o.Append(Encoding.UTF8.GetBytes("a🙂"));
        Assert.Equal("a", o.Take(2));
        Assert.Equal("🙂", o.Take());
    }

    [Fact]
    public void Output_waits_when_full_and_takes_in_bounded_slices()
    {
        var o = new TerminalOutput(10);
        Assert.False(o.Append(Encoding.ASCII.GetBytes("abcdefghijkl")));
        Assert.False(o.WaitForRoom(TimeSpan.Zero));
        Assert.Equal(5, o.Take(5).Length);
        Assert.True(o.WaitForRoom(TimeSpan.Zero));
    }
}
