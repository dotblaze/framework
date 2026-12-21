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

    [Fact]
    public async Task Notification_groups_cannot_be_joined_by_guests_or_other_users()
    {
        var (_, ownerCookies, id) = await User("notification-owner@example.com");
        var (_, otherCookies, _) = await User("notification-other@example.com");
        await using var owner = await Connect(ownerCookies);
        await using var other = await Connect(otherCookies);
        await using var guest = await Connect();
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.On<JsonElement>("notification", m => received.TrySetResult(m));

        foreach (var listener in new[] { guest, other })
        {
            await Assert.ThrowsAsync<HubException>(() => listener.InvokeAsync<List<JsonElement>?>("Subscribe", $"notification:User.{id}"));
            await Assert.ThrowsAsync<HubException>(() => listener.InvokeAsync("Unsubscribe", $"notification:User.{id}"));
            // The old group name may still be a public channel, but must not receive notifications.
            await listener.InvokeAsync<List<JsonElement>?>("Subscribe", $"User.{id}");
        }
        var leaked = new List<JsonElement>();
        guest.On<JsonElement>("notification", m => { lock (leaked) leaked.Add(m); });
        other.On<JsonElement>("notification", m => { lock (leaked) leaked.Add(m); });
        var guestBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guest.On<JsonElement>("broadcast", _ => guestBarrier.TrySetResult());
        other.On<JsonElement>("broadcast", _ => otherBarrier.TrySetResult());
        await app.Run(async () =>
        {
            var user = await Models.User.FindOrFail(id);
            await user.NotifyNow(new PrivateNotice());
            await Broadcast.Send(new NotificationBarrier(id));
        });
        Assert.Equal("private notice", (await received.Task.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("data").GetProperty("message").GetString());
        await Task.WhenAll(guestBarrier.Task, otherBarrier.Task).WaitAsync(TimeSpan.FromSeconds(10));
        lock (leaked) Assert.Empty(leaked);
    }

    public sealed class PrivateNotice : Notification
    {
        public override string[] Via(object notifiable) => ["broadcast"];
        public override object ToArray(object notifiable) => new { message = "private notice" };
    }

    public sealed record NotificationBarrier(long UserId) : IShouldBroadcastNow
    {
        public IEnumerable<Channel> BroadcastOn() => [new Channel($"User.{UserId}")];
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
    public async Task Leaving_channels_never_joined_stores_nothing_and_names_and_counts_are_limited()
    {
        var (_, cookies, _) = await User("presence-cache@example.com");
        await using var guest = await Connect();
        await guest.InvokeAsync("Unsubscribe", "presence-made-up");
        Assert.False(await app.Run(() => Cache.Has("presence:presence-made-up")));
        await Assert.ThrowsAsync<HubException>(() => guest.InvokeAsync<List<JsonElement>?>("Subscribe", new string('x', 201)));

        await using var member = await Connect(cookies);
        await member.InvokeAsync<List<JsonElement>>("Subscribe", "presence-online");
        Assert.True(await app.Run(() => Cache.Has("presence:presence-online")));
        await member.InvokeAsync("Unsubscribe", "presence-online");
        var members = await app.Run(() => Cache.Get<JsonElement>("presence:presence-online"));
        Assert.True(members.ValueKind == JsonValueKind.Undefined || members.GetArrayLength() > 0);   // no empty list stays behind

        for (var i = 0; i < 500; i++) await guest.InvokeAsync<List<JsonElement>?>("Subscribe", "public-" + i);
        await guest.InvokeAsync<List<JsonElement>?>("Subscribe", "public-0");
        await Assert.ThrowsAsync<HubException>(() => guest.InvokeAsync<List<JsonElement>?>("Subscribe", "one-too-many"));
        await guest.InvokeAsync("Unsubscribe", "public-0");
        await guest.InvokeAsync<List<JsonElement>?>("Subscribe", "one-too-many");
    }

    [Fact]
    public async Task The_client_script_is_served()
    {
        var script = await app.Client().Get("/_dotblaze/echo.js");
        script.AssertOk().AssertSee("class DotBlazeEcho", escape: false).AssertHeader("Cache-Control", "public, max-age=31536000, immutable");
    }
}
