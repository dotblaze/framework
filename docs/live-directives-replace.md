# live:replace

Recreate a subtree instead of reconciling its existing nodes. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

`live:replace` discards and recreates an element's children from the new render rather than morphing them individually. `.self` replaces the entire element:

```html
<div live:replace>
    <span>{{ Model.Count }}</span>
</div>
<div live:replace.self>Recreate this element too</div>
```

Replacement loses client-only element state, focus, and external widget instances in the replaced subtree. It also means newly created elements can run `live:init` again. Use it only when recreation is intentional; prefer `live:ignore` for a widget that must retain its own DOM. Do not combine replacement and ignore directives on the same element.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
