# Deferred Work

**DotBlaze has no `[Defer]` attribute.** Choose the supported mechanism for the work you actually want to postpone: plain `live:model` for local edits, `live:init` for a follow-up action, or lazy rendering for an entire component.

- [Defer Form Updates](#defer-form-updates)
- [Load After Initial Rendering](#load-after-initial-rendering)
- [Behavior and Limits](#behavior-and-limits)
- [Related Documentation](#related-documentation)

<a name="defer-form-updates"></a>
## Defer Form Updates

```html
<form live:submit="Save">
    <label>Title <input live:model="Title" /></label>
    <button type="submit">Save</button>
</form>
```

Plain `live:model` keeps edits locally until the next component request; no extra `.defer` modifier or attribute is needed. The `Save` action receives the pending updates before it runs. Validate and authorize on the server. This does not defer the component's initial render.

<a name="load-after-initial-rendering"></a>
## Load After Initial Rendering

```csharp
public class DeferredCount : LiveComponent
{
    public int? Count { get; set; }

    public async Task LoadCount()
    {
        await Gate.Authorize("view-post-count"); // Application-defined ability.
        Count = await Post.Query().Count();
    }
}
```

```html
@model DeferredCount
<section live:init="LoadCount">
    <p>Posts: {{ Model.Count }}</p>
    <span live:loading live:target="LoadCount">Loading…</span>
</section>
```

`live:init` runs once for each newly initialized element. The component has already run its initial `Mount()` and rendered. For viewport-triggered component mounting instead, use `<live:deferred-count lazy />` and put the expensive initial work in `Mount()`.

<a name="behavior-and-limits"></a>
## Behavior and Limits

A preserved, morphed element does not rerun `live:init`; a replaced element or reloaded page can. Initialization actions should be safe to repeat. `live:init` is not a queue, a retry policy, or a guarantee that expensive code never runs again. Lazy rendering postpones `Mount()` and view rendering, but not `Boot()` or initial snapshot creation.

Pending form edits are browser state, not durable storage. Navigating away can discard them. Do not use a client-side loaded flag as authorization or as the sole protection against repeated side effects.

<a name="related-documentation"></a>
## Related Documentation

[Data binding](live.md#data-binding) · [Initialization](live.md#init-and-intersect) · [Lazy loading](live.md#lazy-loading)
