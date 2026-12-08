# Islands

Use [`@island`](live-blade-island.md) to render part of a Live component independently while sharing the component's state and actions.

```html
@model Dashboard
<section>
    <h1>{{ Model.Title }}</h1>
    @island(name: 'revenue', lazy: true)
        @placeholder
            <p role="status" style="min-height:4rem">Loading revenue…</p>
        @endplaceholder
        <p>{{ Model.Revenue }}</p>
        <button type="button" live:click="$refresh">Refresh revenue</button>
    @endisland
</section>
```

The island body is not evaluated until visible. Refreshing it executes the normal component update lifecycle but renders only that body. A normal parent render preserves existing islands unless they use `always: true`.

## Islands versus nested components

- **Island:** part of one component, with shared properties, actions, validation errors, and snapshot. Useful for expensive independent regions of the same screen.
- **Nested component:** a separate component instance with its own properties, actions, snapshot, and lifecycle. Ordinary parent parameters apply only on first render; use `[Reactive]`, `[Modelable]`, or events for later communication.

Use a nested component for reusable UI with independent state. Use an island when the region belongs to the same component and only its rendering should be isolated.

See the [directive reference](live-blade-island.md) for named targets, lazy/deferred loading, placeholders, nesting, append/prepend modes, and limits. Island requests are serialized per component to protect shared state; they do not run in parallel.

[Component nesting](live-essentials-nesting-components.md) · [Security](live.md#action-security)
