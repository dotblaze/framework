using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.SignalR;

namespace DotBlaze;

/// <summary>A channel anyone can listen to.</summary>
public record Channel(string Name)
{
    /// <summary>The full name browsers subscribe to: "posts", "private-orders.1", "presence-chat.1".</summary>
    public virtual string FullName => Name;
}

/// <summary>A channel only users authorized by <see cref="Broadcast.Channel(string, Delegate)"/> can listen to.</summary>
public sealed record PrivateChannel(string Name) : Channel(Name)
{
    public override string FullName => "private-" + Name;
}

/// <summary>A private channel that also tells its members who else is listening (here, joining, leaving).</summary>
public sealed record PresenceChannel(string Name) : Channel(Name)
{
    public override string FullName => "presence-" + Name;
}

/// <summary>
/// An event that is also sent to browsers listening on its channels, like Laravel's ShouldBroadcast. It is broadcast
/// through the queue (immediately with <see cref="IShouldBroadcastNow"/>, or with the sync driver).
/// <code>
/// public sealed record OrderShipped(Order Order) : IShouldBroadcast
/// {
///     public IEnumerable&lt;Channel&gt; BroadcastOn() => [new PrivateChannel($"orders.{Order.Id}")];
/// }
/// </code>
/// </summary>
public interface IShouldBroadcast
{
    IEnumerable<Channel> BroadcastOn();

    /// <summary>The event name browsers listen for (default: the class name).</summary>
    string BroadcastAs() => GetType().Name;

    /// <summary>The data sent (default: the event itself, serialized like a model response).</summary>
    object? BroadcastWith() => this;

    /// <summary>Whether to broadcast this time.</summary>
    bool BroadcastWhen() => true;

    /// <summary>The queue the broadcast job goes to (default: the connection's default queue).</summary>
    string? BroadcastQueue => null;
}

/// <summary>Broadcast right away, without the queue.</summary>
public interface IShouldBroadcastNow : IShouldBroadcast;

/// <summary>Broadcasting: channel authorization, sending events, and the browser script.</summary>
public static class Broadcast
{
    static ChannelRegistry Registry => Facade.Resolve<ChannelRegistry>();

    /// <summary>
    /// Authorize a private or presence channel. Parameters in braces are passed by name after the user; a parameter
    /// typed as a model is fetched by its key. Return <c>true</c>/<c>false</c>, or for a presence channel the member's
    /// public data (or null to refuse):
    /// <code>
    /// Broadcast.Channel("orders.{order}", (User user, Order order) => user.Id == order.UserId);
    /// Broadcast.Channel("chat.{roomId}", (User user, long roomId) => new { user.Id, user.Name });
    /// </code>
    /// </summary>
    public static void Channel(string pattern, Delegate authorize) => Registry.Add(pattern, authorize);

    /// <summary>Broadcast an event now (its listeners do not run): <c>await Broadcast.Send(new OrderShipped(order)).ToOthers()</c>.</summary>
    public static PendingBroadcast Send(IShouldBroadcast e) => new(e);

    /// <summary>The script tag of the browser client (load SignalR's <c>signalr.js</c> before it).</summary>
    public static IHtmlContent Scripts() => new HtmlString($"<script src=\"/_dotblaze/echo.js?v={EchoScript.Version}\"></script>");
}

public sealed class PendingBroadcast(IShouldBroadcast e)
{
    string? except;

    /// <summary>Not to the browser that made the current request (its <c>X-Socket-ID</c> header, which the client script sends).</summary>
    public PendingBroadcast ToOthers()
    {
        except = ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext?.Request.Headers["X-Socket-ID"].ToString() is { Length: > 0 } id ? id : null;
        return this;
    }

    public System.Runtime.CompilerServices.TaskAwaiter GetAwaiter() => Facade.Resolve<Broadcaster>().Send(e, except).GetAwaiter();
}

/// <summary>Sends events to SignalR groups (one per channel). With a backplane, also from queue workers.</summary>
internal sealed class Broadcaster(IServiceProvider services)
{
    public async Task Send(IShouldBroadcast e, string? exceptConnection = null)
    {
        if (!e.BroadcastWhen()) return;
        var data = JsonSerializer.SerializeToElement(e.BroadcastWith(), ModelJson.Options);
        await SendRaw(e.BroadcastOn().Select(c => c.FullName), e.BroadcastAs(), data, exceptConnection);
    }

    public async Task SendRaw(IEnumerable<string> channels, string name, JsonElement data, string? exceptConnection)
    {
        var hub = services.GetService<IHubContext<BroadcastHub>>()
            ?? throw new InvalidOperationException("Broadcasting needs the web application (SignalR is not registered).");
        foreach (var channel in channels)
        {
            var clients = exceptConnection is null ? hub.Clients.Group(channel) : hub.Clients.GroupExcept(channel, exceptConnection);
            await clients.SendAsync("broadcast", new { channel, @event = name, data }, Job.CurrentCancellation);
        }
    }

    /// <summary>From the event dispatcher: through the queue unless IShouldBroadcastNow.</summary>
    public async Task Dispatch(IShouldBroadcast e)
    {
        if (!e.BroadcastWhen()) return;
        if (e is IShouldBroadcastNow) { await Send(e); return; }
        var pending = new BroadcastEvent
        {
            Channels = [.. e.BroadcastOn().Select(c => c.FullName)],
            Name = e.BroadcastAs(),
            Data = JsonSerializer.SerializeToElement(e.BroadcastWith(), ModelJson.Options),
        }.Dispatch();
        if (e.BroadcastQueue is { } queue) _ = pending.OnQueue(queue);
        await pending;
    }
}

/// <summary>The queued broadcast of an event.</summary>
public sealed class BroadcastEvent : Job, IShouldQueue
{
    public List<string> Channels { get; init; } = [];
    public string Name { get; init; } = "";
    public JsonElement Data { get; init; }

    public override Task Handle() => Service<Broadcaster>().SendRaw(Channels, Name, Data, null);
}

/// <summary>Channel authorization callbacks (singleton).</summary>
internal sealed partial class ChannelRegistry
{
    readonly List<(Regex Pattern, Delegate Authorize)> channels = [];

    internal void Add(string pattern, Delegate authorize)
    {
        var returns = authorize.Method.ReturnType;
        if (returns == typeof(void) || returns == typeof(Task) || returns == typeof(ValueTask))
            throw new ArgumentException($"The callback of channel '{pattern}' returns nothing, so it cannot authorize anyone. Return true or false (or the member's data).", nameof(authorize));
        var regex = new Regex("^" + Parameter().Replace(Regex.Escape(pattern).Replace("\\{", "{"), "(?<$1>[^.]+)") + "$");
        lock (channels) channels.Add((regex, authorize));
    }

    /// <summary>The callback's result for this user and channel name (without prefix): null when refused.</summary>
    internal async Task<object?> Authorize(IAuthenticatable user, string name)
    {
        Delegate? authorize = null;
        Match? match = null;
        lock (channels)
        {
            foreach (var (pattern, callback) in channels)
            {
                var m = pattern.Match(name);
                if (m.Success) { (authorize, match) = (callback, m); break; }
            }
        }
        if (authorize is null || match is null) return null;

        var parameters = authorize.Method.GetParameters();
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (i == 0)
            {
                if (!p.ParameterType.IsInstanceOfType(user)) return null;
                args[i] = user;
                continue;
            }
            var raw = match.Groups[p.Name!].Success ? match.Groups[p.Name!].Value : null;
            if (ModelJson.IsModel(p.ParameterType))
            {
                args[i] = await FindModel(p.ParameterType, raw);
                if (args[i] is null) return null;   // a missing model: refused
            }
            else args[i] = Values.To(raw, p.ParameterType);
        }

        object? result;
        try { result = authorize.DynamicInvoke(args); }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
        result = await Unwrap(result);
        return result is false ? null : result;
    }

    /// <summary>The value of a Task or ValueTask; null (refused) for one without a value.</summary>
    static async Task<object?> Unwrap(object? result)
    {
        if (result is ValueTask plain) result = plain.AsTask();
        else if (result?.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            result = type.GetMethod(nameof(ValueTask<int>.AsTask))!.Invoke(result, null);
        if (result is not Task task) return result;
        await task;
        var value = task.GetType().GetProperty("Result")?.GetValue(task);
        // An async method without a result is a Task<VoidTaskResult> at run time.
        return value?.GetType().FullName == "System.Threading.Tasks.VoidTaskResult" ? null : value;
    }

    static async Task<object?> FindModel(Type type, string? id)
    {
        if (id is null) return null;
        var task = (Task)typeof(Model<>).MakeGenericType(type).GetMethod("Find", [typeof(object)])!.Invoke(null, [id])!;
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task);
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Parameter();
}

/// <summary>Who is in each presence channel, in a cache store (so with redis every server sees everyone).</summary>
internal sealed class PresenceStore
{
    static string Key(string channel) => "presence:" + channel;

    public sealed record Member(string ConnectionId, JsonElement Data);

    /// <summary>Add the connection; returns everyone here (one entry per member) and whether the member is new.</summary>
    internal Task<(List<JsonElement> Here, bool Changed)> Join(string channel, string connectionId, JsonElement data) =>
        Change(channel, members =>
        {
            var joined = members.All(m => !JsonElement.DeepEquals(m.Data, data));
            members.RemoveAll(m => m.ConnectionId == connectionId);
            members.Add(new Member(connectionId, data));
            return (joined, data);
        });

    /// <summary>Remove the connection; returns whether the member left (no other connection of theirs remains).</summary>
    internal async Task<JsonElement?> Leave(string channel, string connectionId)
    {
        JsonElement? left = null;
        await Change(channel, members =>
        {
            var member = members.FirstOrDefault(m => m.ConnectionId == connectionId);
            if (member is null) return (false, default);
            members.Remove(member);
            var gone = members.All(m => !JsonElement.DeepEquals(m.Data, member.Data));
            if (gone) left = member.Data;
            return (gone, member.Data);
        });
        return left;
    }

    async Task<(List<JsonElement> Here, bool Changed)> Change(string channel, Func<List<Member>, (bool Changed, JsonElement Data)> change)
    {
        var changed = false;
        List<JsonElement> here = [];
        await Cache.Lock("presence-lock:" + channel, TimeSpan.FromSeconds(10)).Block(TimeSpan.FromSeconds(5), async () =>
        {
            var members = await Cache.Get<List<Member>>(Key(channel)) ?? [];
            changed = change(members).Changed;
            if (members.Count == 0) await Cache.Forget(Key(channel));
            else await Cache.Put(Key(channel), members, TimeSpan.FromDays(1));
            here = members.Select(m => m.Data).DistinctBy(d => d.GetRawText()).ToList();
        });
        return (here, changed);
    }
}

/// <summary>Which channels each connection subscribed to (this server only), to leave presence channels on disconnect.</summary>
internal sealed class ConnectionChannels
{
    internal const int Max = 500;
    readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> channels = new();
    internal void Add(string connection, string channel) => channels.GetOrAdd(connection, _ => new())[channel] = 0;
    /// <summary>Whether the connection may add the channel (joining one again is always allowed).</summary>
    internal bool HasRoom(string connection, string channel) => !channels.TryGetValue(connection, out var set) || set.ContainsKey(channel) || set.Count < Max;
    /// <summary>False when the connection had not joined the channel.</summary>
    internal bool Remove(string connection, string channel) => channels.TryGetValue(connection, out var set) && set.TryRemove(channel, out _);
    internal IEnumerable<string> Drop(string connection) => channels.TryRemove(connection, out var set) ? set.Keys : [];
}

internal static class EchoScript
{
    public static readonly byte[] Content = Load();
    public static readonly string Version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Content))[..12].ToLowerInvariant();

    static byte[] Load()
    {
        using var stream = typeof(EchoScript).Assembly.GetManifestResourceStream("DotBlaze.Broadcasting.echo.js")!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
