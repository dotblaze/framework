# live:confirm

Ask the user to confirm before a browser-triggered action. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Cancel and authorization](#cancel-and-authorization)

<a name="usage-and-behavior"></a>

## Usage and behavior

`live:dirty` shows an element while local state differs from the accepted server state. `live:target` limits it to specific properties (including nested paths). `live:offline` shows an element while the browser reports it is offline. Both support `.remove`, `.class`, `.class.remove`, and `.attr`:

```html
<span live:dirty live:target="Form.Title">Unsaved changes</span>
<button live:dirty.attr="disabled">Available when clean</button>
<span live:offline>Connection lost</span>
<button live:click="Delete(7)" live:confirm="Delete this post?">Delete</button>
```

`live:confirm` uses the browser's confirmation dialog before an action. Cancel prevents the action and the element's default behavior. Offline detection uses `navigator.onLine`; a server error still raises `live:error`. Failed updates retain local changes for the next explicit attempt; actions are not automatically retried.

<a name="cancel-and-authorization"></a>

## Cancel and authorization

```html
<button type="button" live:click="Delete(7)" live:confirm="Delete this post permanently?">Delete</button>
```

Cancel prevents the action. This is the native browser confirm dialog, not a modal component or typed confirmation prompt. A caller can bypass this UI entirely; authorize the record inside `Delete` and enforce any business confirmation policy on the server.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
