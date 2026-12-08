# @island

`@island` isolates a region of a Live component's Blade view. Actions inside it update that region without rendering the rest of the view. Islands share their component's properties, actions, validation, and lifecycle; they are not child components.

## Basic usage

In `resources/views/live/counter.blade.html`, using a `Counter` with a writable `Count` property and an `Increment()` action:

```html
@model Counter
<section>
    <p>Outside the island: {{ Model.Count }}</p>

    @island(name: 'counter')
        <p>Inside the island: {{ Model.Count }}</p>
        <button type="button" live:click="Increment">Increment</button>
    @endisland

    <button type="button" live:click="$refresh" live:island="counter">
        Refresh counter
    </button>
</section>
```

Clicking Increment changes the shared `Count`, but only the island's HTML is rendered and patched. The outside paragraph keeps its previous output until a normal component update. On a normal component update, existing islands keep their HTML by default.

An unnamed `@island ... @endisland` works too. Actions inside it automatically target its stable, compiler-generated identity. Use a name to target it from outside; islands with the same name update together.

## Options

```html
@island(name: 'revenue', lazy: true)
    @placeholder
        <p role="status" style="min-height:4rem">Loading revenue…</p>
    @endplaceholder

    <p>Revenue: {{ Model.Revenue }}</p>
@endisland
```

| Option | Default | Behavior |
| --- | --- | --- |
| `name` | `null` | Optional name for external targeting. |
| `lazy` | `false` | Render the body when the placeholder enters the viewport. |
| `defer` | `false` | Render the body after page initialization, without waiting for visibility. Takes precedence over `lazy`. |
| `skip` | `false` | Leave the body unrendered initially; target the island to load it. Used alone, it schedules no request. |
| `always` | `false` | Re-render an already loaded island when its surrounding component or island renders. |

Lazy, deferred, and skipped islands do not evaluate their body initially. Put expensive work in properties/methods evaluated inside that body, not in `Mount()`, `Boot()`, or `Rendering()`: those hooks belong to the whole component and are not deferred by an island.

`@placeholder ... @endplaceholder` is optional and must be directly inside an island. It appears only before the body is first loaded. Without it, the initial wrapper is empty. Give lazy placeholders a visible size so they can enter the viewport.

## Targeting and nesting

`live:click`, `live:submit`, live model updates, polling, initialization, intersection actions, and Alpine `$live` calls inside an island use that island by default. A `live:island="name"` attribute on the action element overrides that target.

```html
@island(name: 'outer')
    <p>{{ Model.Count }}</p>
    @island(name: 'inner')
        <p>{{ Model.Count }}</p>
    @endisland
@endisland
```

Updating `outer` preserves `inner`. Set `always: true` on `inner` to update it with `outer`. A lazy outer island must load before an inner island can be targeted.

Alpine can target an island explicitly:

```html
<button type="button" x-data x-on:click="$live.$island('counter').Increment()">Increment</button>
<button type="button" x-data x-on:click="$live.$island('counter').$refresh()">Refresh</button>
```

The scoped proxy also supports `$set('Count', 5)` and `$toggle('Open')`.

For flat feeds, `live:island.append="feed"` and `live:island.prepend="feed"` add the new body instead of replacing existing content. The Alpine equivalent is `$live.$island('feed', { mode: 'append' }).LoadMore()`. Return only the new items, not the entire accumulated feed. The first load replaces a placeholder even when append/prepend is requested. These two modes reject islands containing nested islands or child components, whose identities cannot be duplicated safely.

## Limits and security

- Declare islands in the component's main `.blade.html` view, not in included partials or layouts. Keep the component's single root element outside the islands.
- Do not put an island inside a Blade loop, conditional, section, or placeholder. Put the loop/conditional inside the island instead. Nested islands are supported directly inside another island.
- Island bodies use `Model` and view services, not local template variables from outside the island. The compiler extracts their render functions.
- Each island has a `<div>` wrapper. Place it where a `div` is valid, not directly inside `table`, `tbody`, `tr`, or `select`.
- Island requests remain queued per component, unlike Livewire's parallel island requests. This avoids overlapping responses overwriting shared state.
- A region is not an authorization boundary. Normal signed snapshots, CSRF checks, persistent middleware, locked-property rules, and action validation still apply. Target IDs/names must exist in the signed snapshot, and actions must authorize access to data themselves.
- `SkipRender()` suppresses both full and island HTML; state and effects still update normally.

[Islands and child components](live-features-islands.md) · [Placeholders](live-blade-placeholder.md) · [Live installation](live.md#installation) · [Security](live.md#action-security)
