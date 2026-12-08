# Alpine

Use the bundled Alpine runtime for client-only interaction and the `$live` bridge for server state.

- [Usage](#usage)

<a name="usage"></a>

## Usage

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
