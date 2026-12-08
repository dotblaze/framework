using System.Text.Json;
using PanelNotification = DotBlaze.Notifications.Notification;

namespace DotBlaze.Panel.Live;

/// <summary>
/// The topbar bell and the notifications slide-over (Panel.DatabaseNotifications()): the signed-in user's database
/// notifications, newest first, with mark as read, mark all as read, remove and clear.
/// </summary>
[LiveName("panel::database-notifications")]
public sealed class DatabaseNotificationsComponent(PanelRuntime runtime) : LiveComponent
{
    const int Limit = 50;
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string? TenantKey { get; set; }
    public IReadOnlyList<DatabaseNotificationItem> Items { get; private set; } = [];
    public int UnreadCount { get; private set; }
    public PanelOptions Options { get; private set; } = null!;
    public override string View => "/Views/Panel/DatabaseNotifications.blade.html";

    public override Task Mount() => runtime.Initialize(PanelId, TenantKey);
    public override Task Hydrate() => runtime.Initialize(PanelId, TenantKey);
    public override Task Updating(string property, object? value) => throw new LiveException("Notifications have no editable state.");

    static INotifiable User() => Auth.User<IAuthenticatable>() as INotifiable ?? throw new AuthorizationException();

    public override async Task Rendering()
    {
        Options = PanelContext.Current.Panel ?? throw new AuthorizationException();
        if (!Options.HasDatabaseNotifications) throw new AuthorizationException();
        var user = User();
        UnreadCount = await user.UnreadNotifications().Count();
        Items = (await user.Notifications().Take(Limit).Get()).Select(n => new DatabaseNotificationItem(n, Parse(n))).ToArray();
    }

    static PanelNotification Parse(DatabaseNotification record)
    {
        try
        {
            using var document = JsonDocument.Parse(record.Data);
            var notification = PanelNotification.FromArray(document.RootElement.Clone());
            return notification.TitleText is null ? notification.Title(Pages.Page.Words(record.Type)) : notification;
        }
        catch (JsonException) { return PanelNotification.Make().Title(Pages.Page.Words(record.Type)); }
    }

    async Task<DatabaseNotification> Find(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) throw new AuthorizationException();
        return await User().Notifications().Where(n => n.Id == id).First() ?? throw new AuthorizationException();
    }

    public async Task MarkAsRead(string id) => await (await Find(id)).MarkAsRead();
    public async Task MarkAsUnread(string id) => await (await Find(id)).MarkAsUnread();
    public async Task Remove(string id) => await (await Find(id)).Delete();
    public async Task MarkAllAsRead() => await User().MarkNotificationsAsRead();
    public async Task ClearAll() => await User().DeleteNotifications();

    /// <summary>Runs a notification action: marks the notification as read when the action asks to, then opens its URL.</summary>
    public async Task Open(string id, string action)
    {
        var record = await Find(id);
        var definition = Parse(record).ActionList.FirstOrDefault(a => a.Name == action) ?? throw new AuthorizationException();
        if (definition.MarksAsRead) await record.MarkAsRead();
        if (definition.UrlValue is { } url) Redirect(url);
    }

    /// <summary>Refreshes the list (polling, and the "panel-database-notifications-sent" event dispatched for broadcasts).</summary>
    [On("panel-database-notifications-sent")]
    public void Refresh() { }
}

/// <summary>A stored notification and its parsed content.</summary>
public sealed record DatabaseNotificationItem(DatabaseNotification Record, DotBlaze.Notifications.Notification Notification);
