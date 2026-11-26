using SampleApp.Models;

namespace SampleApp.LiveComponents;

/// <summary>Unread count in the navigation: polls every 15 seconds and updates at once on events.</summary>
public class NotificationBell : LiveComponent
{
    public int Unread { get; private set; }

    public override async Task Rendering() => Unread = Auth.User<User>() is { } user ? await user.UnreadNotifications().Count() : 0;

    // Dispatched by NotificationList, and from the browser when a broadcast notification arrives (see the layout).
    [On("notifications-read")]
    [On("notification-received")]
    public void Refresh() { }
}
