# live:ref

Give an element a name for component-local JavaScript access. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

Name an element for access within its owning component:

```html
<div x-data>
    <input live:ref="search" live:model="Search" />
    <button type="button" x-on:click="$live.$refs.search.focus()">Focus search</button>
</div>
```

From plain JavaScript, use `Live.find(componentId).refs.search`. Names are component-local, including teleported elements, and should be unique within that component. Reacquire refs after updates rather than retaining a reference to an element that may have been replaced. A ref is a DOM reference, not serializable server state.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
