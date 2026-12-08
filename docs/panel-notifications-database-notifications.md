# Database notifications

Use the panel bell for messages a reader should be able to revisit or mark as read.

```csharp
panel.DatabaseNotifications().DatabaseNotificationsPolling("30s");   // null turns polling off

Notification.Make().Title("Report ready").Warning()
    .Actions(NotificationAction.Make("open").Label("Open").Url("/admin/reports").MarkAsRead())
    .SendToDatabase(user);
```

The topbar shows a bell with the unread count. It opens a slide-over where the user can open, mark as read or unread,
remove, "Mark all as read" and "Clear". The user model must implement `INotifiable` and have the `notifications` table
(see [Notifications](notifications.md)). Each user only sees and changes their own notifications. Call
`Dispatch("panel-database-notifications-sent")` to refresh the bell at once.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/database-notifications-dark.png">
  <img src="images/panel/database-notifications.png" alt="Notifications: Toasts and the database notification slide-over.">
</picture>
