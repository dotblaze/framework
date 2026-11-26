using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>Public, private, and presence channels over the in-memory SignalR hub.</summary>
[Collection("app")]
public class BroadcastingTest(BlogApp app) : IClassFixture<BlogApp>
{
    async Task<HubConnection> Connect(CookieContainer? cookies = null)
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, "/broadcasting"), o =>
            {
                o.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                if (cookies is not null) o.Headers["Cookie"] = cookies.GetCookieHeader(app.Server.BaseAddress);
            })
            .Build();
        await hub.StartAsync();
        return hub;
    }

    async Task<(HttpClient Browser, CookieContainer Cookies, long Id)> User(string email)
    {
        var (browser, cookies) = app.BrowserWithCookies();
        await app.SignUp(email, browser);
        long id = 0;
        await ServiceScope.Run(app.Services, async () => id = (await Models.User.Where(u => u.Email == email).FirstOrFail()).Id);
        return (browser, cookies, id);
    }

    [Fact]
    public async Task Public_channels_receive_broadcast_events()
    {
        await using var guest = await Connect();
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        guest.On<JsonElement>("broadcast", m => received.TrySetResult(m));
        Assert.Null(await guest.InvokeAsync<List<JsonElement>?>("Subscribe", "posts"));

        var (author, _, _) = await User("broadcaster@example.com");
        await author.Submit("/posts/create", "/posts", new() { ["Title"] = "Broadcast hello", ["Body"] = "Body." });

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("posts", message.GetProperty("channel").GetString());
        Assert.Equal("PostCreated", message.GetProperty("event").GetString());
        Assert.Equal("Broadcast hello", message.GetProperty("data").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Private_channels_are_authorized()
    {
        var (_, cookies, id) = await User("private@example.com");
        await using var own = await Connect(cookies);
        await own.InvokeAsync<List<JsonElement>?>("Subscribe", $"private-users.{id}");
        await Assert.ThrowsAsync<HubException>(() => own.InvokeAsync<List<JsonElement>?>("Subscribe", $"private-users.{id + 1000}"));
        await Assert.ThrowsAsync<HubException>(() => own.InvokeAsync<List<JsonElement>?>("Subscribe", "private-unknown"));

        await using var guest = await Connect();
        await Assert.ThrowsAsync<HubException>(() => guest.InvokeAsync<List<JsonElement>?>("Subscribe", $"private-users.{id}"));

        // An event sent to the private channel reaches only its subscriber.
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        own.On<JsonElement>("broadcast", m => received.TrySetResult(m));
        await ServiceScope.Run(app.Services, async () => await Broadcast.Send(new Ping(id)));
        Assert.Equal("pong", (await received.Task.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("data").GetProperty("message").GetString());
    }

    public sealed record Ping(long UserId) : IShouldBroadcastNow
    {
        public IEnumerable<Channel> BroadcastOn() => [new PrivateChannel($"users.{UserId}")];
        public object BroadcastWith() => new { message = "pong" };
    }

    [Fact]
    public async Task Presence_channels_track_members()
    {
        var (_, aliceCookies, _) = await User("alice@example.com");
        var (_, bobCookies, _) = await User("bob@example.com");

        await using var alice = await Connect(aliceCookies);
        var events = new List<string>();
        var leaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.On<JsonElement>("presence", m =>
        {
            lock (events) events.Add($"{m.GetProperty("type").GetString()}:{m.GetProperty("member").GetProperty("name").GetString()}");
            if (m.GetProperty("type").GetString() == "leaving") leaving.TrySetResult();
        });
        var here = await alice.InvokeAsync<List<JsonElement>>("Subscribe", "presence-online");
        Assert.Contains(here, m => m.GetProperty("name").GetString() == "Ali");

        var bob = await Connect(bobCookies);
        var bobHere = await bob.InvokeAsync<List<JsonElement>>("Subscribe", "presence-online");
        Assert.True(bobHere.Count >= 2);

        await bob.DisposeAsync();
        await leaving.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (events) Assert.Equal(["joining:Ali", "leaving:Ali"], events);   // both users are named "Ali" by SignUp
    }

    [Fact]
    public async Task The_client_script_is_served()
    {
        var script = await app.Client().Get("/_dotblaze/echo.js");
        script.AssertOk().AssertSee("class DotBlazeEcho", escape: false).AssertHeader("Cache-Control", "public, max-age=31536000, immutable");
    }
}
