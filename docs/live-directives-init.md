# live:init

Trigger an action after an element first initializes in the browser. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [A complete initialization action](#a-complete-initialization-action)

<a name="usage-and-behavior"></a>

## Usage and behavior

`live:init` calls an action once when that DOM element is initialized. Unlike `Mount()`, which runs before initial server rendering, this action runs in a follow-up browser request:

```html
<div live:init="LoadSummary">
    <span live:loading live:target="LoadSummary">Loading summary…</span>
</div>
```

An existing morphed element does not run init again; a genuinely replaced/new element does. Make initialization actions safe to repeat, since a page reload creates new elements. The directive is distinct from the document event named `live:init`, which announces that the JavaScript runtime is ready.

`live:intersect` runs an action when the element crosses a viewport threshold:

```html
<div live:intersect.once="LoadMore">Load the next page when visible</div>
<div live:intersect.half="TrackVisible">At least half visible</div>
<div live:intersect.full="TrackFullyVisible">Entirely visible</div>
<div live:intersect.leave="PausePreview">Leaving the viewport</div>
```

| Modifier | Meaning |
|---|---|
| `.enter` | Entering the threshold; default |
| `.leave` | Leaving the threshold, only after having entered |
| `.once` | Stop observing after the matching event fires once |
| `.half` | Intersection threshold `0.5` |
| `.full` | Intersection threshold `1` |

Without `.half`/`.full`, entering means any intersection. Elements need nonzero dimensions. Observers are removed when their elements/components are removed or the page navigates away. This is a general action trigger; [lazy loading](live.md#lazy-loading) remains the way to defer constructing a whole component.

<a name="a-complete-initialization-action"></a>

## A complete initialization action

```csharp
public class Summary : LiveComponent
{
    public bool Ready { get; set; }
    public void LoadSummary() => Ready = true;
}
```

```html
@model Summary
<section live:init="LoadSummary">
    <p>{{ Model.Ready ? "Summary ready" : "Preparing summary…" }}</p>
</section>
```

Replace the demo flag with an authorized query when needed. Repeated initialization must not duplicate writes.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
