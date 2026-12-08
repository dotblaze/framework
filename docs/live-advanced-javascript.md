# JavaScript

Integrate browser behavior with component state using the public Live API and Alpine bridge. Keep one runtime instance and clean up page-level subscriptions.

- [Alpine bridge](#alpine-bridge)
- [JavaScript API and hooks](#javascript-api-and-hooks)
- [Read and commit a value](#read-and-commit-a-value)
- [Cleanup on navigation](#cleanup-on-navigation)

<a name="alpine-bridge"></a>

## Alpine bridge

The standalone runtime registers the Anchor, Collapse, Focus, Intersect, Mask, Morph, Persist, Resize and Sort plugins in `js/plugins/index.js`. Alpine works inside components. `$live` reads and changes the component from Alpine:

```html
<div x-data>
    <span x-text="$live.Count"></span>
    <button x-on:click="$live.Increment()">+</button>
    <button x-on:click="$live.Count = 0; $live.$commit()">Reset</button>
</div>
```

Reading a property returns its value, assigning sets it for the next request (like `live:model`), and any other name calls that action. `$live.$refresh()` and `$live.$commit()` send a request. To confirm before an action, stop the click in Alpine:

```html
<button live:click="Delete({{ post.Id }})" x-data x-on:click="if (!confirm('Delete this post?')) $event.stopImmediatePropagation()">Delete</button>
```

For shared Alpine state use `$live.$entangle("Name")`, or `.live` to commit changes immediately:

```html
<div x-data="{ title: $live.$entangle('Title').live }">
    <input x-model="title" />
</div>
```

The value is initialized from the component and stays synchronized in both directions. Without `.live`, local changes are sent with the next component request. Entanglements are released when Alpine removes the element.

<a name="javascript-api-and-hooks"></a>

## JavaScript API and hooks

| | |
|---|---|
| `Live.dispatch(name, data, to)` | Dispatch an event to listening components (and as a window event). `to` limits it to components with that name (`"order-status"`) or one instance (`"@" + id`). |
| `Live.find(id)`, `Live.all()` | Component objects (`data`, `memo`, `commit(calls)`). |
| `Live.find(id).get(path)`, `.set(path, value)` | Read state including pending edits, or set a value for the next commit. |
| `Live.find(id).cancelUpload(property)` | Cancel an in-progress upload for that property. |
| `Live.find(id).refs.name` | Find an element declared with `live:ref="name"`; Alpine can use `$live.$refs.name`. |
| `Live.navigate(url)` | Navigate to another same-origin page without reloading the runtime. |
| `Live.init(element)` | Initialize freshly inserted component markup containing signed snapshots. |
| `Live.hook(name, callback)` | Subscribe to a lifecycle hook; returns an unsubscribe function. |
| `live:error` window event | A request failed (`detail.status`, `detail.body`). |
| `live:upload-error` window event | An upload was refused (`detail.message`). |

`live:init` fires on `document` after the JavaScript API is ready, before the first components initialize. Hooks receive `{ component }`; morph hooks also receive `{ el }`:

```html
<script>
document.addEventListener("live:init", () => {
    Live.hook("component.init", ({ component }) => initializeWidgets(component.el));
    Live.hook("morph.updated", ({ el }) => initializeWidgets(el));
    Live.hook("component.destroy", ({ component }) => disposeWidgets(component.el));
});
</script>
```

Available hooks are `component.init`, `component.destroy`, `morph.updating`, and `morph.updated`. Widget initialization should be idempotent. The morph hooks surround a component's entire DOM update.

<a name="read-and-commit-a-value"></a>

## Read and commit a value

```javascript
const component = Live.find(componentId);
component.set("Title", "Updated title");
await component.commit([{ method: "Save", params: [] }]);
```

`componentId` comes from the owning root’s `live:id` attribute; `Title` and `Save` must exist on that component. Do not retain an instance after navigation destroys it. Browser access does not bypass server validation, locked properties, or authorization.

<a name="cleanup-on-navigation"></a>

## Cleanup on navigation

```javascript
const unsubscribe = Live.hook("morph.updated", ({ el }) => {
    // Initialize your widget idempotently inside el.
});
document.addEventListener("live:navigating", unsubscribe, { once: true });
```

For app-wide hooks, register only once and retain them intentionally. For page-scoped hooks, unsubscribe and let the destination initialize its own integration. Scripts inserted as component HTML are not a reliable mount hook.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
