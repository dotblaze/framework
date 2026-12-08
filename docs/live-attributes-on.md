# Event Listeners

`[On("event-name")]` is a supported method attribute. It registers a public component method as a listener for events delivered by `Dispatch` or `Live.dispatch`.

- [Listen and Dispatch](#listen-and-dispatch)
- [Receive Typed Data](#receive-typed-data)
- [Targeting and Limits](#targeting-and-limits)
- [Related Documentation](#related-documentation)

<a name="listen-and-dispatch"></a>
## Listen and Dispatch

```csharp
public class PostList : LiveComponent
{
    [On("post-created")]
    [On("post-deleted")]
    public void Refresh() { }
}
```

An empty listener is sufficient when `Rendering()` or a computed getter fetches fresh data. It still causes a normal component request and render.

From another component's successful action:

```csharp
Dispatch("post-created", new { id = post.Id, title = post.Title });
```

Or from browser code:

```javascript
Live.dispatch("post-created", { id: 7, title: "New post" });
```

Dispatch also fires a window event. Alpine can listen with `x-on:post-created.window`.

<a name="receive-typed-data"></a>
## Receive Typed Data

```csharp
public sealed record PostEvent(long Id, string Title);

public string LatestTitle { get; set; } = "";

[On("post-created")]
public void Added(PostEvent post) => LatestTitle = post.Title;
```

The payload is deserialized into the listener's parameter type; JSON property matching is case-insensitive. Treat the payload as one object, not named argument injection. Multiple `[On]` attributes are allowed, and all registered methods for the event run. Async listeners should return `Task`.

<a name="targeting-and-limits"></a>
## Targeting and Limits

`DispatchTo<PostList>("post-created", data)` targets that component type; `DispatchSelf("post-created", data)` targets the current instance. JavaScript uses `Live.dispatch(name, data, "post-list")`, or `"@" + componentId` for one instance.

Event names are literal strings; DotBlaze does not implement attribute-name interpolation or special broadcast-channel `[On]` syntax. Forward broadcast events from Echo explicitly with `Live.dispatch`.

Any browser can forge a dispatch or call a public listener action. Never trust IDs, claims, or prices supplied in event data. Authorize and query authoritative records inside the listener when needed. Events do not make listeners private, provide durable delivery, or span browsers without a separate broadcast transport.

<a name="related-documentation"></a>
## Related Documentation

[Events](live.md#events) · [Broadcast forwarding](live.md#listening-for-broadcasts) · [Action security](live.md#action-security)
