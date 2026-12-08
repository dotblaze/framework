# Events

Coordinate components with named events rather than sharing their internal state. An event listener is still a server action and must authorize access.

- [Dispatch and listen](#dispatch-and-listen)
- [Forward broadcasts](#forward-broadcasts)
- [Page-specific subscriptions](#page-specific-subscriptions)
- [Avoid duplicate updates](#avoid-duplicate-updates)

<a name="dispatch-and-listen"></a>

## Dispatch and listen

`Dispatch(name, data)` sends an event to every component on the page that listens to it with `[On(name)]`, and fires a window event with that name (listen with Alpine's `x-on:name.window`). From the sample, marking notifications as read refreshes the bell in the navigation:

```csharp
public class NotificationList : LiveComponent
{
    public async Task MarkAllRead()
    {
        await Auth.User<User>()!.MarkNotificationsAsRead();
        Dispatch("notifications-read");
    }
}

public class NotificationBell : LiveComponent
{
    [On("notifications-read")]
    [On("notification-received")]
    public void Refresh() { }
}
```

A listener method may take the event data as a parameter. `DispatchTo<T>(name, data)` reaches only components of type `T`; `DispatchSelf(name, data)` only this one. From JavaScript, `Live.dispatch(name, data)` does the same, and `Live.dispatch(name, data, "order-status")` reaches only components with that name (`"@" + id` for a single instance). That is how components react to [broadcasts](live.md#listening-for-broadcasts).

<a name="forward-broadcasts"></a>

## Forward broadcasts

A component reacts to a [broadcast event](broadcasting.md) in two parts: the Echo client in the browser receives the event and forwards it with `Live.dispatch`, and the component listens with `[On]`. Each event the component receives is an ordinary request to the server, so the listener can query the database and the component renders again.

**1. Broadcast an event** (see [defining broadcast events](broadcasting.md#defining-broadcast-events)). From the sample app:

```csharp
public sealed record PostCreated(Post Post) : IShouldBroadcastNow
{
    public IEnumerable<Channel> BroadcastOn() => [new Channel("posts")];

    public object BroadcastWith() => new { id = Post.Id, title = Post.Title, author = Post.User?.Name };
}
```

```csharp
await Event.Dispatch(new PostCreated(post));
```

Private and presence channels also need an [authorization callback](broadcasting.md#authorizing-channels) in `routes/channels.cs`; public channels do not.

**2. Forward it to components.** Create the Echo client once in the layout, after `{{ Live.Scripts() }}`, and dispatch each event the whole application cares about:

```html
<script src="~/build/signalr.js"></script>
{{ Broadcast.Scripts() }}
<script>
    if (!window.Echo) {
        window.Echo = new DotBlazeEcho();
        Echo.notification(n => Live.dispatch("notification-received", n));
        Echo.channel("posts").listen("PostCreated", e => Live.dispatch("post-created", e));
    }
</script>
```

The `if` matters with [page navigation](live.md#navigation), which runs the new page's inline scripts again: without it every navigation would open another connection and add the listeners twice.

**3. Listen in the component.** An empty method is enough to render again with fresh data, as the sample's post list does:

```csharp
public class PostSearch : LiveComponent
{
    [On("post-created")]
    public void Refresh() { }
}
```

To use the event's data, take it as a parameter. The broadcast JSON is read into the parameter's type, and property names ignore case:

```csharp
public sealed record PostCreatedData(long Id, string Title, string? Author);

[On("post-created")]
public void Added(PostCreatedData post) => LatestTitle = post.Title;
```

<a name="page-specific-subscriptions"></a>

## Page-specific subscriptions

When the channel name holds an id, such as a private channel for one order, subscribe from the page's view and push the script to the layout's `@stack('scripts')`. Pass the component's name as the third argument so only that component receives the event:

```html
{{-- orders/Show.blade.html --}}
@model Order
@extends('layouts.app')

@section('content')
    {{ await Live.Render<OrderStatus>(new { Order = Model }) }}
@endsection

@push('scripts')
<script>
    Echo.private("orders.{{ Model.Id }}")
        .listen("OrderShipped", e => Live.dispatch("order-shipped", e, "order-status"))
        .error(e => console.warn("Not allowed to listen to this order.", e));

    // With page navigation, leave the channel when the page is left.
    document.addEventListener("live:navigating", () => Echo.leave("orders.{{ Model.Id }}"), { once: true });
</script>
@endpush
```

```csharp
public class OrderStatus : LiveComponent
{
    public Order Order { get; set; } = null!;

    [On("order-shipped")]
    public Task Refresh() => Order.Refresh();
}
```

```csharp
// routes/channels.cs
Broadcast.Channel("orders.{order}", (User user, Order order) => user.Id == order.UserId);
```

Keep these scripts in the layout or the page view, not in the component's own view: a component's markup is updated in place when it renders again, and scripts inside it do not run then, nor when a [lazy](live.md#lazy-loading) component loads.

`Echo.leave(name)` removes the channel and its listeners. Subscribing to a channel that is already open reuses it, so calling `.listen` again for the same event without leaving first adds a second listener.

#### Leaving Out the Sender

When an action in a component broadcasts an event, the browser that ran the action usually already shows the change. Broadcast with [`ToOthers()`](broadcasting.md#only-to-others) to skip it: live component requests send the `X-Socket-ID` header automatically once Echo is connected.

```csharp
public async Task Save()
{
    var comment = await Comment.Create(new { Body, PostId });
    await Broadcast.Send(new CommentPosted(comment)).ToOthers();
}
```

<a name="avoid-duplicate-updates"></a>

## Avoid duplicate updates

When an action in a component broadcasts an event, the browser that ran the action usually already shows the change. Broadcast with [`ToOthers()`](broadcasting.md#only-to-others) to skip it: live component requests send the `X-Socket-ID` header automatically once Echo is connected.

```csharp
public async Task Save()
{
    var comment = await Comment.Create(new { Body, PostId });
    await Broadcast.Send(new CommentPosted(comment)).ToOthers();
}
```

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
