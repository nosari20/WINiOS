using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class PendingRequestsTests
{
    [Fact]
    public async Task Texts_request_completes_or_times_out()
    {
        var pending = new PendingRequests();
        var (id, result) = pending.Start(TimeSpan.FromSeconds(1));
        pending.Complete(id, new Dictionary<string, string> { ["1"] = "a" });
        var texts = await result;
        Assert.NotNull(texts);
        Assert.Equal("a", texts!["1"]);

        var (_, late) = pending.Start(TimeSpan.FromMilliseconds(50));
        Assert.Null(await late);
    }

    [Fact]
    public async Task Unknown_or_repeated_completions_are_ignored()
    {
        var pending = new PendingRequests();
        pending.Complete(999, new Dictionary<string, string>());
        var (id, result) = pending.Start(TimeSpan.FromSeconds(1));
        pending.Complete(id, new Dictionary<string, string> { ["1"] = "first" });
        pending.Complete(id, new Dictionary<string, string> { ["1"] = "second" });
        Assert.Equal("first", (await result)!["1"]);
    }

    [Fact]
    public void Each_request_gets_its_own_id()
    {
        var pending = new PendingRequests();
        Assert.NotEqual(pending.Start(TimeSpan.FromSeconds(1)).Id, pending.Start(TimeSpan.FromSeconds(1)).Id);
    }
}
