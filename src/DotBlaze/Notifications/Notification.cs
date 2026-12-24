using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// Something that can receive notifications (usually the User model). <see cref="RouteNotificationFor"/> tells each
/// channel where to deliver; override it for other property names or custom channels.
/// </summary>
public interface INotifiable
{
    /// <summary>
    /// "mail": the Email property; "database": the model itself; "broadcast": the SignalR group "{Type}.{Id}"
    /// (an authenticated user joins its own group). Other channels: null unless overridden.
    /// </summary>
    object? RouteNotificationFor(string channel, Notification? notification = null) => channel switch
    {
        "mail" => GetType().GetProperty("Email")?.GetValue(this),
        "database" => this,
        "broadcast" => Notifiables.BroadcastGroup(this),
        _ => null,
    };
}

/// <summary>
/// A notification sent over one or more channels: <c>await user.Notify(new InvoicePaid { Invoice = invoice })</c>.
/// Add <see cref="IShouldQueue"/> to send it through the queue; its data must then be public properties (like a <see cref="Job"/>).
/// The static members are the Laravel <c>Notification</c> facade.
/// </summary>
public abstract class Notification
{
    /// <summary>Set per notifiable when sent; the id of the database notification row.</summary>
    public string? Id { get; set; }

    /// <summary>Channel names: "mail", "database", "broadcast", "slack", "vonage", or a custom channel.</summary>
    public abstract string[] Via(object notifiable);

    public virtual MailMessage ToMail(object notifiable) =>
        throw new NotImplementedException($"{GetType().Name} is sent via mail but does not override ToMail().");

    public virtual SlackMessage ToSlack(object notifiable) =>
        throw new NotImplementedException($"{GetType().Name} is sent via slack but does not override ToSlack().");

    public virtual VonageMessage ToVonage(object notifiable) =>
        throw new NotImplementedException($"{GetType().Name} is sent via vonage but does not override ToVonage().");

    /// <summary>Data stored for the "database" channel (serialized to JSON). Defaults to <see cref="ToArray"/>.</summary>
    public virtual object ToDatabase(object notifiable) => ToArray(notifiable);

    /// <summary>Data sent to the browser for the "broadcast" channel. Defaults to <see cref="ToArray"/>.</summary>
    public virtual object ToBroadcast(object notifiable) => ToArray(notifiable);

    public virtual object ToArray(object notifiable) =>
        throw new NotImplementedException($"{GetType().Name} needs ToArray() (or ToDatabase()/ToBroadcast()) for its channels.");

    /// <summary>Stored in the type column and sent as "type" when broadcasting. Defaults to the class name.</summary>
    public virtual string DatabaseType => GetType().Name;

    /// <summary>Queue name for a queued notification (null = the connection's default queue).</summary>
    public virtual string? Queue => null;
    public virtual TimeSpan? Delay => null;

    // ---- facade ----

    /// <summary>Send to one notifiable or a list of them (queued if the notification is <see cref="IShouldQueue"/>).</summary>
    public static Task Send(object notifiables, Notification notification) =>
        Facade.Resolve<INotificationDispatcher>().Send(Notifiables.List(notifiables), notification);

    /// <summary>Send immediately, even if the notification is <see cref="IShouldQueue"/>.</summary>
    public static Task SendNow(object notifiables, Notification notification, string[]? channels = null) =>
        Facade.Resolve<INotificationDispatcher>().SendNow(Notifiables.List(notifiables), notification, channels);

    /// <summary>On-demand notification to an address that is not a model: <c>Notification.Route("mail", "a@b.c").Notify(n)</c>.</summary>
    public static AnonymousNotifiable Route(string channel, string route) => new AnonymousNotifiable().Route(channel, route);

    /// <summary>Record notifications instead of sending them. See <see cref="NotificationFake"/>.</summary>
    public static NotificationFake Fake()
    {
        var fake = new NotificationFake();
        Facade.Swap<INotificationDispatcher>(fake);
        return fake;
    }
}

public static class NotifiableExtensions
{
    public static Task Notify(this INotifiable notifiable, Notification notification) => Notification.Send(notifiable, notification);
    public static Task NotifyNow(this INotifiable notifiable, Notification notification, string[]? channels = null) =>
        Notification.SendNow(notifiable, notification, channels);

    /// <summary>The notifiable's database notifications, newest first.</summary>
    public static Query<DatabaseNotification> Notifications(this INotifiable notifiable)
    {
        var (type, id) = Notifiables.Morph(notifiable);
        return DatabaseNotification.Where(n => n.NotifiableType == type && n.NotifiableId == id).OrderByDesc(n => n.CreatedAt);
    }

    public static Query<DatabaseNotification> UnreadNotifications(this INotifiable notifiable) => notifiable.Notifications().Where(n => n.ReadAt == null);
    public static Query<DatabaseNotification> ReadNotifications(this INotifiable notifiable) => notifiable.Notifications().Where(n => n.ReadAt != null);

    /// <summary>Mark every unread notification as read; returns how many changed.</summary>
    public static Task<int> MarkNotificationsAsRead(this INotifiable notifiable)
    {
        var (type, id) = Notifiables.Morph(notifiable);
        var now = Date.UtcNow.UtcDateTime;
        return DatabaseNotification.Where(n => n.NotifiableType == type && n.NotifiableId == id && n.ReadAt == null).AsQueryable()
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now).SetProperty(n => n.UpdatedAt, now));
    }

    /// <summary>Delete every database notification of the notifiable; returns how many were deleted.</summary>
    /// <remarks>Unordered on purpose: MySQL refuses a DELETE built from the ordered Notifications() query.</remarks>
    public static Task<int> DeleteNotifications(this INotifiable notifiable)
    {
        var (type, id) = Notifiables.Morph(notifiable);
        return DatabaseNotification.Where(n => n.NotifiableType == type && n.NotifiableId == id).AsQueryable().ExecuteDeleteAsync();
    }
}

internal static class Notifiables
{
    public static List<object> List(object notifiables) => notifiables is System.Collections.IEnumerable many and not string
        ? many.Cast<object>().ToList()
        : [notifiables];

    public static object Key(object notifiable) => notifiable switch
    {
        IAuthenticatable user => user.GetAuthIdentifier(),
        _ => notifiable.GetType().GetProperty("Id")?.GetValue(notifiable)
             ?? throw new InvalidOperationException($"{notifiable.GetType().Name} has no Id to address notifications to."),
    };

    /// <summary>notifiable_type / notifiable_id columns, like Laravel's morph columns (class name, key as text).</summary>
    public static (string Type, string Id) Morph(object notifiable) =>
        (notifiable.GetType().Name, Convert.ToString(Key(notifiable), System.Globalization.CultureInfo.InvariantCulture)!);

    public static string BroadcastGroup(object notifiable)
    {
        var (type, id) = Morph(notifiable);
        return $"{type}.{id}";
    }

    /// <summary>Same notifiable: the same instance, or the same type and key.</summary>
    public static bool Same(object a, object b) =>
        ReferenceEquals(a, b) || a.GetType() == b.GetType() && a is not AnonymousNotifiable && Equals(Key(a), Key(b));
}

/// <summary>A notification channel. Register a custom one with <c>services.AddNotificationChannel&lt;SmsChannel&gt;("sms")</c>.</summary>
public interface INotificationChannel
{
    Task Send(object notifiable, Notification notification);
}

public static class NotificationServiceCollectionExtensions
{
    public static IServiceCollection AddNotificationChannel<T>(this IServiceCollection services, string name) where T : class, INotificationChannel =>
        services.AddKeyedScoped<INotificationChannel, T>(name);
}

public interface INotificationDispatcher
{
    Task Send(IReadOnlyList<object> notifiables, Notification notification);
    Task SendNow(IReadOnlyList<object> notifiables, Notification notification, string[]? channels = null);
}

internal sealed class NotificationSender : INotificationDispatcher
{
    public async Task Send(IReadOnlyList<object> notifiables, Notification notification)
    {
        if (notification is not IShouldQueue)
        {
            await SendNow(notifiables, notification);
            return;
        }

        // One job per notifiable and channel (like Laravel), so a failing channel is retried on its own.
        var original = notification.Id;
        try
        {
            foreach (var notifiable in notifiables)
            {
                notification.Id = original ?? Guid.NewGuid().ToString();
                foreach (var channel in notification.Via(notifiable))
                    await DotBlaze.Queue.Push(SendQueuedNotification.For(notifiable, notification, channel), notification.Queue, notification.Delay);
            }
        }
        finally { notification.Id = original; }
    }

    public async Task SendNow(IReadOnlyList<object> notifiables, Notification notification, string[]? channels = null)
    {
        var original = notification.Id;
        var services = ServiceScope.Current;
        foreach (var notifiable in notifiables)
        {
            notification.Id = original ?? Guid.NewGuid().ToString();
            foreach (var channel in channels ?? notification.Via(notifiable))
            {
                if (notifiable is AnonymousNotifiable && channel == "database") continue;
                await Channel(services, channel).Send(notifiable, notification);
                Instrumentation.Emit(() => new NotificationSent(notifiable, notification, channel));
            }
        }
    }

    static INotificationChannel Channel(IServiceProvider services, string name) => name switch
    {
        "mail" => new MailChannel(),
        "database" => new DatabaseChannel(),
        "broadcast" => new BroadcastChannel(services),
        // The app's own channel comes first, so one it registered as "slack" keeps working.
        _ => services.GetKeyedService<INotificationChannel>(name) ?? name switch
        {
            "slack" => new SlackChannel(services.GetRequiredService<IConfiguration>()),
            "vonage" => new VonageChannel(services.GetRequiredService<IConfiguration>()),
            _ => throw new InvalidOperationException($"Unknown notification channel '{name}'. Register it with services.AddNotificationChannel<T>(\"{name}\")."),
        },
    };
}

internal sealed class MailChannel : INotificationChannel
{
    public Task Send(object notifiable, Notification notification)
    {
        // Like Laravel: a notifiable without a mail route is skipped.
        var route = notifiable is INotifiable n ? n.RouteNotificationFor("mail", notification) : null;
        if (route is null or "") return Task.CompletedTask;
        return Facade.Resolve<IMailer>().SendMessage(notification.ToMail(notifiable), new MailRecipients(MailAddress.From(route), [], []));
    }
}

internal sealed class DatabaseChannel : INotificationChannel
{
    public async Task Send(object notifiable, Notification notification)
    {
        var target = notifiable is INotifiable n ? n.RouteNotificationFor("database", notification) ?? notifiable : notifiable;
        var (type, id) = Notifiables.Morph(target);
        var now = Date.UtcNow.UtcDateTime;
        var record = new DatabaseNotification
        {
            Id = notification.Id ?? Guid.NewGuid().ToString(),
            Type = notification.DatabaseType,
            NotifiableType = type,
            NotifiableId = id,
            Data = JsonSerializer.Serialize(notification.ToDatabase(notifiable), ModelJson.Options),
            CreatedAt = now,
            UpdatedAt = now,
        };
        await ((IModel)record).SaveQuietly();
    }
}

/// <summary>A row of the notifications table (Laravel's DatabaseNotification).</summary>
[Table("notifications")]
public sealed class DatabaseNotification : Model<DatabaseNotification>
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string NotifiableType { get; set; } = "";
    public string NotifiableId { get; set; } = "";
    /// <summary>The JSON from <see cref="Notification.ToDatabase"/>.</summary>
    public string Data { get; set; } = "{}";
    public DateTime? ReadAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    /// <summary>A value from the data, e.g. <c>n.Get&lt;string&gt;("title")</c> (keys are camelCase JSON names).</summary>
    public T? Get<T>(string key) =>
        JsonDocument.Parse(Data).RootElement.TryGetProperty(key, out var value) ? value.Deserialize<T>(ModelJson.Options) : default;

    public T DataAs<T>() => JsonSerializer.Deserialize<T>(Data, ModelJson.Options)!;

    public bool Read() => ReadAt is not null;
    public bool Unread() => ReadAt is null;

    public Task MarkAsRead()
    {
        if (ReadAt is not null) return Task.CompletedTask;
        ReadAt = Date.UtcNow.UtcDateTime;
        return Save();
    }

    public Task MarkAsUnread()
    {
        ReadAt = null;
        return Save();
    }
}

/// <summary>A notifiable that is just addresses: <c>Notification.Route("mail", "a@b.c").Notify(...)</c>.</summary>
public sealed class AnonymousNotifiable : INotifiable
{
    public Dictionary<string, string> Routes { get; set; } = [];

    public AnonymousNotifiable Route(string channel, string route)
    {
        if (channel == "database") throw new InvalidOperationException("The database channel does not support on-demand notifications.");
        Routes[channel] = route;
        return this;
    }

    public object? RouteNotificationFor(string channel, Notification? notification = null) => Routes.GetValueOrDefault(channel);

    public Task Notify(Notification notification) => Notification.Send(this, notification);
    public Task NotifyNow(Notification notification) => Notification.SendNow(this, notification);
}

/// <summary>Internal job for queued notifications: one notifiable, one channel.</summary>
public sealed class SendQueuedNotification : Job, IShouldQueue
{
    public required string NotifiableType { get; init; }
    public required JsonElement Notifiable { get; init; }
    public required string NotificationType { get; init; }
    public required JsonElement Notification { get; init; }
    public required string Channel { get; init; }
    internal override bool Encrypted => IsEncrypted(NotificationType);
    internal override Type RoutedType => Type.GetType(NotificationType) ?? GetType();

    internal static SendQueuedNotification For(object notifiable, Notification notification, string channel) => new()
    {
        NotifiableType = notifiable.GetType().AssemblyQualifiedName!,
        Notifiable = JsonSerializer.SerializeToElement(notifiable, notifiable.GetType(), JobSerializer.Options),
        NotificationType = notification.GetType().AssemblyQualifiedName!,
        Notification = JsonSerializer.SerializeToElement(notification, notification.GetType(), JobSerializer.Options),
        Channel = channel,
    };

    public override Task Handle()
    {
        var notifiable = Notifiable.Deserialize(Type.GetType(NotifiableType, throwOnError: true)!, JobSerializer.Options)!;
        var notification = (Notification)Notification.Deserialize(Type.GetType(NotificationType, throwOnError: true)!, JobSerializer.Options)!;
        return Facade.Resolve<INotificationDispatcher>().SendNow([notifiable], notification, [Channel]);
    }
}

public sealed record SentNotification(object Notifiable, Notification Notification, string[] Channels);

public sealed class NotificationFake : INotificationDispatcher
{
    readonly List<SentNotification> sent = [];

    public IReadOnlyList<SentNotification> All { get { lock (sent) return [.. sent]; } }

    public IEnumerable<TNotification> SentTo<TNotification>(object notifiable) where TNotification : Notification =>
        All.Where(s => Notifiables.Same(s.Notifiable, notifiable)).Select(s => s.Notification).OfType<TNotification>();

    public Task Send(IReadOnlyList<object> notifiables, Notification notification) => SendNow(notifiables, notification);

    public Task SendNow(IReadOnlyList<object> notifiables, Notification notification, string[]? channels = null)
    {
        lock (sent)
            foreach (var notifiable in notifiables)
                sent.Add(new SentNotification(notifiable, notification, channels ?? notification.Via(notifiable)));
        return Task.CompletedTask;
    }

    public void AssertSentTo<TNotification>(object notifiable, Func<TNotification, bool>? predicate = null) where TNotification : Notification
    {
        if (!SentTo<TNotification>(notifiable).Any(n => predicate?.Invoke(n) ?? true))
            throw new InvalidOperationException($"Notification {typeof(TNotification).Name} was not sent to that notifiable.");
    }

    /// <summary>Sent on demand (<see cref="Notification.Route"/>) to this route, e.g. ("mail", "a@b.c").</summary>
    public void AssertSentOnDemand<TNotification>(string channel, string route, Func<TNotification, bool>? predicate = null) where TNotification : Notification
    {
        if (!All.Any(s => s.Notifiable is AnonymousNotifiable a && a.Routes.GetValueOrDefault(channel) == route
                          && s.Notification is TNotification n && (predicate?.Invoke(n) ?? true)))
            throw new InvalidOperationException($"Notification {typeof(TNotification).Name} was not sent on demand to {channel} {route}.");
    }

    public void AssertNotSentTo<TNotification>(object notifiable, Func<TNotification, bool>? predicate = null) where TNotification : Notification
    {
        if (SentTo<TNotification>(notifiable).Any(n => predicate?.Invoke(n) ?? true))
            throw new InvalidOperationException($"Notification {typeof(TNotification).Name} was not expected, but was sent.");
    }

    public void AssertCount(int expected)
    {
        if (All.Count != expected) throw new InvalidOperationException($"Expected {expected} notifications, but {All.Count} were sent.");
    }

    public void AssertNothingSent()
    {
        if (All.Count > 0) throw new InvalidOperationException($"Expected no notifications, but {All.Count} were sent.");
    }
}
