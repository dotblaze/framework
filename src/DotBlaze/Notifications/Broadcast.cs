using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;

namespace DotBlaze;

/// <summary>
/// The SignalR hub of broadcasting, mapped at the broadcasting.path config (default /broadcasting).
/// A logged-in user joins the internal group "notification:{UserType}.{id}" (notifications arrive as the "notification" client event).
/// Browsers call <see cref="Subscribe"/> for channels; events arrive as "broadcast" and presence changes as "presence".
/// </summary>
internal sealed class BroadcastHub(AuthOptions options, ChannelRegistry registry, PresenceStore presence, ConnectionChannels subscriptions, IServiceProvider services) : Hub
{
    internal const string NotificationPrefix = "notification:";
    internal const int MaxChannelLength = 200;

    public override async Task OnConnectedAsync()
    {
        if (Context.User?.FindFirstValue(ClaimTypes.NameIdentifier) is { } id && options.UserType != typeof(IAuthenticatable))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"{NotificationPrefix}{options.UserType.Name}.{id}");
        await base.OnConnectedAsync();
    }

    /// <summary>
    /// Join a channel: "posts", "private-orders.1", or "presence-chat.1". Private and presence channels are authorized by
    /// <see cref="Broadcast.Channel"/>; a presence channel returns its members.
    /// </summary>
    public async Task<List<JsonElement>?> Subscribe(string channel)
    {
        if (string.IsNullOrEmpty(channel) || channel.Length > MaxChannelLength) throw new HubException($"Channel names have 1 to {MaxChannelLength} characters.");
        if (channel.StartsWith(NotificationPrefix, StringComparison.Ordinal)) throw new HubException("Notification groups cannot be subscribed to.");
        if (!subscriptions.HasRoom(Context.ConnectionId, channel)) throw new HubException($"A connection can listen on at most {ConnectionChannels.Max} channels.");
        var isPresence = channel.StartsWith("presence-", StringComparison.Ordinal);
        var name = isPresence ? channel["presence-".Length..] : channel.StartsWith("private-", StringComparison.Ordinal) ? channel["private-".Length..] : null;
        JsonElement? member = null;
        if (name is not null)
        {
            object? result = null;
            await ServiceScope.Use(services, async () =>
            {
                if (Context.User?.FindFirstValue(ClaimTypes.NameIdentifier) is { } id
                    && await services.GetRequiredService<AuthManager>().FindUserById(id) is { } user)
                    result = await registry.Authorize(user, name);
            });
            if (result is null) throw new HubException($"Not allowed to listen on {channel}.");
            if (isPresence)
                member = result is true
                    ? JsonSerializer.SerializeToElement(new { id = Context.User!.FindFirstValue(ClaimTypes.NameIdentifier) })
                    : JsonSerializer.SerializeToElement(result, ModelJson.Options);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, channel);
        subscriptions.Add(Context.ConnectionId, channel);
        if (member is not { } data) return null;

        List<JsonElement> here = [];
        var joined = false;
        await ServiceScope.Use(services, async () => (here, joined) = await presence.Join(channel, Context.ConnectionId, data));
        if (joined) await Clients.OthersInGroup(channel).SendAsync("presence", new { channel, type = "joining", member = data });
        return here;
    }

    public async Task Unsubscribe(string channel)
    {
        if (string.IsNullOrEmpty(channel)) return;
        if (channel.StartsWith(NotificationPrefix, StringComparison.Ordinal)) throw new HubException("Notification groups cannot be unsubscribed from.");
        // Only channels this connection joined: anything else would let a guest create cache entries for any name.
        if (!subscriptions.Remove(Context.ConnectionId, channel)) return;
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, channel);
        if (channel.StartsWith("presence-", StringComparison.Ordinal)) await Leave(channel);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        foreach (var channel in subscriptions.Drop(Context.ConnectionId).Where(c => c.StartsWith("presence-", StringComparison.Ordinal)))
            await Leave(channel);
        await base.OnDisconnectedAsync(exception);
    }

    async Task Leave(string channel)
    {
        JsonElement? left = null;
        await ServiceScope.Use(services, async () => left = await presence.Leave(channel, Context.ConnectionId));
        if (left is { } member) await Clients.Group(channel).SendAsync("presence", new { channel, type = "leaving", member });
    }
}

internal sealed class BroadcastChannel(IServiceProvider services) : INotificationChannel
{
    static int warned;

    public async Task Send(object notifiable, Notification notification)
    {
        var group = notifiable is INotifiable n ? n.RouteNotificationFor("broadcast", notification) as string : Notifiables.BroadcastGroup(notifiable);
        if (string.IsNullOrEmpty(group)) return;

        var hub = services.GetService<IHubContext<BroadcastHub>>()
            ?? throw new InvalidOperationException("The broadcast channel needs the web application (SignalR is not registered).");

        // A separate `queue:work` process has no browser connections: without a backplane (broadcasting.driver = redis) nothing arrives.
        if (services.GetService<RunMode>() is { Console: true } && services.GetService<BroadcastBackplane>() is null && Interlocked.Exchange(ref warned, 1) == 0)
            services.GetRequiredService<ILoggerFactory>().CreateLogger("Broadcast").LogWarning(
                "Broadcasting from a console process (e.g. queue:work) reaches no browsers: set broadcasting.driver to redis (DotBlaze.Redis), or run the worker inside the web app (queue.worker = true).");

        await hub.Clients.Group(BroadcastHub.NotificationPrefix + group).SendAsync("notification", new
        {
            id = notification.Id,
            type = notification.DatabaseType,
            data = notification.ToBroadcast(notifiable),
        }, Job.CurrentCancellation);
    }
}

/// <summary>Whether the app was started to run a console command instead of serving HTTP.</summary>
internal sealed record RunMode(bool Console);
