# Notifications

Send a transient message after a save or custom action. For an inbox that survives navigation, use [database notifications](panel-notifications-database-notifications.md).

```csharp
using DotBlaze.Notifications;

Notification.Make().Title("Saved").Body("The post was published.").Success().Send();
Notification.Make().Title("Heads up").Warning().Persistent()
    .Actions(NotificationAction.Make("view").Label("View").Url("/admin/posts/1").Button())
    .Send();
```

`Send()` flashes the toast for the next page load or Live response. Status helpers are `Success()`, `Danger()`,
`Warning()` and `Info()`. You can also set `Icon`, `IconColor`, `Color`, `Duration(ms)`, `Seconds(n)` and `Persistent()`.
The old `TempData["panel.status"]` (with `panel.status-type`) still shows a toast.

To show a toast from a Live component without a reload, dispatch the browser event:

```csharp
Dispatch(Notification.BrowserEvent, Notification.Make().Title("Done").Success().ToArray());
```

Action URLs must be relative or `http(s)`. Data from the client is cleaned by `Notification.FromArray`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/toast-dark.png">
  <img src="images/panel/toast.png" alt="A toast notification after an action">
</picture>
