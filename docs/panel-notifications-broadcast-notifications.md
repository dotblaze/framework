# Broadcast notifications

Enable broadcasting when a signed-in reader should receive a notification while their panel tab is open. Configure the application’s [broadcasting transport](broadcasting.md) first.

```csharp
panel.BroadcastNotifications();                           // uses /build/signalr.js
Notification.Make().Title("Export finished").Broadcast(user);
```

Broadcast notifications appear as toasts in the user's open tabs, through the framework's broadcasting
(`DotBlazeEcho.notification`), and refresh the bell.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/toast-dark.png">
  <img src="images/panel/toast.png" alt="A toast notification after an action">
</picture>
