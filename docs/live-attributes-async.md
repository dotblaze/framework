# Async Actions

DotBlaze supports asynchronous C# actions, but **does not provide an `[Async]` attribute**. Use an ordinary public method returning `Task`; the server awaits it before rendering the response.

- [Writing an Async Action](#writing-an-async-action)
- [Ordering and Limits](#ordering-and-limits)
- [Related Documentation](#related-documentation)

<a name="writing-an-async-action"></a>
## Writing an Async Action

This example assumes your application has the `Post` model used throughout the Live documentation:

```csharp
public class PostCount : LiveComponent
{
    public int Count { get; set; }

    public async Task RefreshCount()
    {
        await Gate.Authorize("view-post-count"); // Define this application ability.
        Count = await Post.Query().Count();
    }
}
```

```html
@model PostCount
<section>
    <p>Posts: {{ Model.Count }}</p>
    <button type="button" live:click="RefreshCount">Refresh</button>
    <span live:loading live:target="RefreshCount">Loading…</span>
</section>
```

Lifecycle hooks such as `Mount()`, `Hydrate()`, and `Rendering()` also return `Task`. Await all work that must finish before the new snapshot is produced.

<a name="ordering-and-limits"></a>
## Ordering and Limits

- A component's browser requests are queued one at a time. Making an action `async` does not opt it into concurrent updates.
- Calls within one update run in order. Independent component updates can share a batch; batch entries are processed sequentially and are not a transaction.
- Use `Task`, not `async void`. The action invoker awaits `Task`; it does not provide a `ValueTask` action contract or return an action's result as a JSON RPC result.
- Asynchronous I/O is still part of the HTTP request. It is not a durable job, automatic retry, or cancellation API.
- For incremental progress, use `await Stream(...)`. For durable long-running work, use the application's queue infrastructure and display its persisted status.

<a name="related-documentation"></a>
## Related Documentation

[Actions](live.md#actions) · [Streaming](live.md#streaming) · [Lifecycle hooks](live.md#lifecycle-hooks) · [Request isolation](live-attributes-isolate.md)
