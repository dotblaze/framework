# live:sort

Reorder direct child items with pointer or keyboard controls. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

Use a sortable container, stable item IDs, and an action accepting the moved ID (a **string**) and its **zero-based** destination position. Elements with `live:sort:item` must be direct children of the `live:sort` container:

```html
<ul live:sort="Reorder" aria-label="Task order">
    @foreach (var task in Model.Tasks)
        <li live:key="task-{{ task.Id }}" live:sort:item="{{ task.Id }}">
            <button type="button" live:sort:handle aria-label="Move task up or down">↕</button>
            <span>{{ task.Title }}</span>
        </li>
    @endforeach
</ul>
```

```csharp
public async Task Reorder(string id, int position)
{
    // Application-specific: authorize the list and item, validate position,
    // persist the new order atomically, then render the authoritative order.
    await SaveTaskOrder(id, position);
}
```

`SaveTaskOrder` above is your application's operation, not a framework method. Never trust browser-supplied IDs or positions; check membership, ownership, and bounds before writing. Keep the result ordered consistently when rendering.

Pointer input uses native HTML drag-and-drop. An optional `live:sort:handle` restricts where dragging starts. Keyboard users can focus an item/handle and use ArrowUp/ArrowDown to move it. This is sorting within one container, not cross-list transfer or a touch-specific sortable library; test pointer behavior on your target devices and retain the keyboard controls.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
