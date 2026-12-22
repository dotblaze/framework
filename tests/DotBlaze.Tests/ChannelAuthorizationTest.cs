namespace DotBlaze.Tests;

/// <summary>What a channel callback may return, and that nothing but a positive answer lets a user in.</summary>
public class ChannelAuthorizationTest
{
    static Task<object?> Authorize(Delegate callback)
    {
        var registry = new ChannelRegistry();
        registry.Add("room", callback);
        return registry.Authorize(new Member(), "room");
    }

    [Fact]
    public async Task Refusals_are_refused_in_every_asynchronous_form()
    {
        Assert.Null(await Authorize((Member _) => false));
        Assert.Null(await Authorize((Member _) => Task.FromResult(false)));
        Assert.Null(await Authorize((Member _) => ValueTask.FromResult(false)));
        Assert.Null(await Authorize(async ValueTask<bool> (Member _) => { await Task.Yield(); return false; }));
        Assert.Null(await Authorize(async ValueTask<object?> (Member _) => { await Task.Yield(); return null; }));
        Assert.Null(await Authorize(object (Member _) => ValueTask.FromResult(false)));
        Assert.Null(await Authorize(object (Member _) => ValueTask.CompletedTask));
        Assert.Null(await Authorize(object (Member _) => Nothing()));
    }

    static async Task Nothing() => await Task.Yield();

    [Fact]
    public async Task Approvals_are_allowed_in_every_asynchronous_form()
    {
        Assert.Equal(true, await Authorize((Member _) => true));
        Assert.Equal(true, await Authorize(async (Member _) => { await Task.Yield(); return true; }));
        Assert.Equal(true, await Authorize(async ValueTask<bool> (Member _) => { await Task.Yield(); return true; }));
        Assert.Equal("data", await Authorize((Member _) => ValueTask.FromResult("data")));
    }

    [Fact]
    public void A_callback_without_an_answer_is_rejected_when_registered()
    {
        Assert.Throws<ArgumentException>(() => new ChannelRegistry().Add("room", (Member _) => { }));
        Assert.Throws<ArgumentException>(() => new ChannelRegistry().Add("room", async (Member _) => await Task.Yield()));
        Assert.Throws<ArgumentException>(() => new ChannelRegistry().Add("room", async ValueTask (Member _) => await Task.Yield()));
    }
}
