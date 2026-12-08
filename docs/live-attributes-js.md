# JavaScript Behavior

**DotBlaze does not implement a `[Js]` attribute.** A C# action runs on the server; it cannot become browser code by adding an attribute. Use the bundled Alpine integration, client bindings, or the documented `Live` JavaScript API for browser behavior.

- [Keep Local Behavior in the Browser](#keep-local-behavior-in-the-browser)
- [Call the Component](#call-the-component)
- [Limits and Script Lifetime](#limits-and-script-lifetime)
- [Related Documentation](#related-documentation)

<a name="keep-local-behavior-in-the-browser"></a>
## Keep Local Behavior in the Browser

```html
<div x-data="{ open: false }">
    <button type="button" x-on:click="open = !open" x-bind:aria-expanded="open">
        Toggle help
    </button>
    <p x-show="open" live:cloak>Choose a short, descriptive title.</p>
</div>
```

`open` belongs to Alpine. Toggling it does not make a server request or change a C# property. `Live.Scripts()` already bundles Alpine; do not load a second copy.

<a name="call-the-component"></a>
## Call the Component

Inside a Live component with a public writable `Title` property and a public `Save()` action:

```html
<div x-data>
    <input live:ref="title" live:model="Title" />
    <button type="button" x-on:click="$live.$refs.title.focus()">Focus</button>
    <button type="button" x-on:click="$live.Save()">Save</button>
</div>
```

`$live.Title` reads current state, including pending edits. Assigning it changes local state for the next request; `$live.$commit()` sends those changes. Calling `$live.Save()` queues the server action. Outside Alpine, resolve a component with `Live.find(componentId)`, then use `get`, `set`, and `commit`.

<a name="limits-and-script-lifetime"></a>
## Limits and Script Lifetime

Scripts placed inside component markup do not execute on morphs or lazy loading. Register reusable behavior in page/layout scripts or an external module and use `Live.hook` for component lifetime. Repeated page navigation can execute inline page scripts again; avoid accumulating global listeners.

Client code is visible and editable. Authorize and validate every sensitive operation on the server. Do not build JavaScript expressions from untrusted text; use state values and `live:text` for display. The CSP runtime uses a restricted expression evaluator rather than arbitrary JavaScript expression compilation.

<a name="related-documentation"></a>
## Related Documentation

[Alpine](live.md#alpine) · [Client bindings](live.md#client-bindings) · [JavaScript API](live.md#javascript-api) · [JavaScript integration guide](live-advanced-javascript.md)
