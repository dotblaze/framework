# Renderless Actions

**There is no `[Renderless]` attribute.** Call the protected `SkipRender()` helper inside an action to suppress the HTML portion of its response while still accepting state changes and sending effects.

- [Skip a Render](#skip-a-render)
- [What Still Runs](#what-still-runs)
- [Limits](#limits)
- [Related Documentation](#related-documentation)

<a name="skip-a-render"></a>
## Skip a Render

```csharp
public class ClientCounter : LiveComponent
{
    public int Count { get; set; }

    public void Increment()
    {
        Count++;
        SkipRender();
    }
}
```

```html
@model ClientCounter
<div>
    <span live:text="Count"></span>
    <button type="button" live:click="Increment">Add one</button>
</div>
```

The response contains the new snapshot. The client accepts it and refreshes state-driven bindings, so `live:text` can show the new count without receiving new component HTML. A server-rendered `{{ Model.Count }}` text node would remain unchanged until a later render.

<a name="what-still-runs"></a>
## What Still Runs

Snapshot verification, persistent middleware, restoration, `Boot()`, `Hydrate()`, property updates, and the action still run. `SkipRender()` skips `Rendering()` and view rendering for that update. `Dehydrate()` and serialization still run; redirects, events, downloads, and stream effects can still be returned.

The flag belongs to the current component instance and request. A later update renders normally unless it also calls `SkipRender()`. If a request contains multiple calls, skipping applies to the final render for that update, not just a single method's imaginary fragment.

<a name="limits"></a>
## Limits

This saves rendering work, not the HTTP request or snapshot payload. It is not a custom JSON response or a way to return a method result to JavaScript. Server-rendered errors, conditional HTML, children, and text do not refresh when HTML is omitted. Do not skip rendering when users need new validation feedback or changed markup.

Keep authorization and validation in the action even when it does not render. Use `live:loading` for request feedback and `live:text` only where displaying client-visible state is appropriate.

<a name="related-documentation"></a>
## Related Documentation

[Redirecting and SkipRender](live.md#redirecting) · [Client bindings](live.md#client-bindings) · [Lifecycle hooks](live.md#lifecycle-hooks)
