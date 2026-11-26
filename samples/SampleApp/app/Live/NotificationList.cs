using SampleApp.Models;

namespace SampleApp.LiveComponents;

public class NotificationList : LiveComponent
{
    public Collection<DatabaseNotification> Items { get; private set; } = new([]);

    public override async Task Rendering() => Items = await Auth.User<User>()!.Notifications().Get();

    public async Task MarkAllRead()
    {
        await Auth.User<User>()!.MarkNotificationsAsRead();
        Dispatch("notifications-read");   // the bell in the navigation refreshes
    }

    [On("notification-received")]
    public void Refresh() { }
}
