using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace DotBlaze;

/// <summary>
/// SignalR hub for the "broadcast" notification channel, mapped at the broadcasting.path config (default /broadcasting).
/// A logged-in user joins the group "{UserType}.{id}"; notifications arrive as the "notification" client event.
/// </summary>
public sealed class BroadcastHub(AuthOptions options) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.FindFirstValue(ClaimTypes.NameIdentifier) is { } id && options.UserType != typeof(IAuthenticatable))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"{options.UserType.Name}.{id}");
        await base.OnConnectedAsync();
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

        await hub.Clients.Group(group).SendAsync("notification", new
        {
            id = notification.Id,
            type = notification.DatabaseType,
            data = notification.ToBroadcast(notifiable),
        }, Job.CurrentCancellation);
    }
}

/// <summary>Whether the app was started to run a console command instead of serving HTTP.</summary>
internal sealed record RunMode(bool Console);
