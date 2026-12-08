# Transitions

**DotBlaze has no `[Transition]` C# attribute.** Its supported animation API is the HTML directive `live:transition`, used for client show/hide changes and elements entering or leaving a morphed component view.

- [Animate Visibility](#animate-visibility)
- [Modifiers](#modifiers)
- [Behavior and Limits](#behavior-and-limits)
- [Related Documentation](#related-documentation)

<a name="animate-visibility"></a>
## Animate Visibility

The component has a writable boolean `Open` property:

```csharp
public bool Open { get; set; }
```

```html
<div>
    <button type="button" live:click="$toggle('Open')" live:bind:aria-expanded="Open">
        Toggle details
    </button>
    <section live:show="Open" live:transition live:cloak aria-label="Details">
        <p>Additional information.</p>
    </section>
</div>
```

`live:show` keeps the element in the DOM and toggles display. `live:cloak` hides it before initialization. Server-rendered conditional elements can also carry `live:transition`; the morphing runtime animates insertion and removal.

<a name="modifiers"></a>
## Modifiers

| Syntax | Behavior |
|---|---|
| `live:transition` | Default 150 ms fade and scale |
| `live:transition.opacity` | Fade only |
| `live:transition.in` | Animate entering only |
| `live:transition.out` | Animate leaving only |
| `live:transition.opacity.300ms` | Fade with a custom duration |
| `live:transition.1s` | One-second duration |

The runtime respects `prefers-reduced-motion`. Give repeated elements stable `live:key` values so animations follow the correct items.

<a name="behavior-and-limits"></a>
## Behavior and Limits

This is the built-in Live animation, not a C# action decorator, page-level View Transitions API, or the full Alpine class-based transition syntax. Avoid Alpine and Live animations competing for the same element's style. A transition changes presentation, not whether an action is authorized or a field is valid.

Hidden interactive content still needs correct accessibility behavior, and dialogs need focus handling and keyboard dismissal beyond an animation. Moving an element with teleport can also change which stylesheet selectors reach it. Keep animation optional; essential state must remain understandable when motion is reduced.

<a name="related-documentation"></a>
## Related Documentation

[Transitions](live.md#transitions) · [Client bindings](live.md#client-bindings) · [Keys](live.md#keys) · [Teleport](live.md#teleport)
