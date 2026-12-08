# live:ignore

Keep third-party widget DOM intact during a server morph. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
