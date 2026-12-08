# live:offline

Indicate that the browser reports a disconnected network. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Not a server health check](#not-a-server-health-check)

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

<a name="not-a-server-health-check"></a>

## Not a server health check

```html
<p live:offline role="status">You appear to be offline. Your edits have not been saved.</p>
<button type="button" live:click="Save" live:offline.attr="disabled">Save</button>
```

This uses `navigator.onLine`. It does not prove your API is reachable, queue writes offline, or synchronize automatically after reconnecting. Provide an explicit retry action and observe `live:error` for server failures.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
