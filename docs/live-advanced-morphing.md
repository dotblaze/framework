# Morphing

Live applies server-rendered HTML to the existing component DOM using morphdom, rather than replacing the entire page after every action.

- [Stable identity](#stable-identity)
- [Third-party widgets](#third-party-widgets)
- [Intentional replacement](#intentional-replacement)
- [Diagnosing wrong retained state](#diagnosing-wrong-retained-state)

<a name="stable-identity"></a>

## Stable identity

Give repeated HTML elements stable, unique `live:key` values so reordering preserves the correct DOM node and widget state:

```html
@foreach (var item in Model.Items)
    <div live:key="item-{{ item.Id }}">{{ item.Name }}</div>
@endforeach
```

Keys should identify records, not their current indexes, and be unique within their owning component. Child component roots are matched by `live:id`; other elements use `live:key`, falling back to the HTML `id`. Continue passing `key` to `Live.Render` or `<live:...>` for nested components.

<a name="third-party-widgets"></a>

## Third-party widgets

Use `live:ignore` around DOM managed by a JavaScript widget (such as a rich-text editor or a custom select). Like Livewire's `wire:ignore`, it keeps the element's attributes and all its contents intact when the component's HTML is patched:

```html
<div live:ignore>
    <div id="editor"></div>
</div>
```

Use `live:ignore.self` to preserve only the element's own attributes (for example, a modal's client-managed class or style), while letting its children update normally:

```html
<div live:ignore.self class="modal">
    <span>{{ Model.Count }}</span>
</div>
```

Both directives work on the component's root too. They only control HTML morphing: event handlers and explicit directives such as `live:model` and `live:loading` still work. An ignored element can still be removed if it is no longer rendered by the server.

<a name="intentional-replacement"></a>

## Intentional replacement

`live:replace` discards and recreates an element's children from the new render rather than morphing them individually. `.self` replaces the entire element:

```html
<div live:replace>
    <span>{{ Model.Count }}</span>
</div>
<div live:replace.self>Recreate this element too</div>
```

Replacement loses client-only element state, focus, and external widget instances in the replaced subtree. It also means newly created elements can run `live:init` again. Use it only when recreation is intentional; prefer `live:ignore` for a widget that must retain its own DOM. Do not combine replacement and ignore directives on the same element.

<a name="diagnosing-wrong-retained-state"></a>

## Diagnosing wrong retained state

A repeated row must keep a record-based key, not its current array index. Preserve a single component root and valid HTML nesting. A third-party editor should own an ignored region and synchronize values through a bound input or the JavaScript API. Scripts inside morphed HTML are not an initialization lifecycle; subscribe to `morph.updated` in a script loaded once. See [JavaScript integration](live-advanced-javascript.md).

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
