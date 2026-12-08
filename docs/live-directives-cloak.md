# live:cloak

Hide initial content until the Live component is initialized. This avoids flashing a client-controlled region before its state is applied.

- [Basic usage](#basic-usage)
- [Limits and progressive enhancement](#limits-and-progressive-enhancement)

<a name="basic-usage"></a>

## Basic usage

```csharp
public bool Open { get; set; }
```

```html
<div>
    <button type="button" live:click="$toggle('Open')">Toggle details</button>
    <section live:cloak live:show="Open">Details</section>
</div>
```

Put `Open` on the owning `LiveComponent` and load `Live.Scripts()` in the layout. The helper emits a CSS rule hiding `[live\:cloak]` elements. Initialization removes the attribute after binding state.

<a name="limits-and-progressive-enhancement"></a>

## Limits and progressive enhancement

Cloak is not loading feedback. For an in-flight action use `live:loading`; for delayed construction use lazy components. Without a working runtime the cloaked content remains hidden, so do not cloak the only essential no-JavaScript form. The markup is still present in HTML: cloak never protects secrets. No modifiers are defined.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
