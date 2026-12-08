# Loading States

Show feedback only for the component, action, or property that is waiting on a request.

- [Usage](#usage)
- [Related local state](#related-local-state)

<a name="usage"></a>

## Usage

Elements with `live:loading` are hidden and shown only while the component is waiting for the server:

```html
<span live:loading>Saving…</span>
<span live:loading.remove>Save</span>                        <!-- hidden while loading -->
<div live:loading.class="opacity-50">...</div>
<div live:loading.class.remove="bg-white">...</div>
<button live:loading.attr="disabled">Save</button>
<span live:loading.flex>...</span>                           <!-- shown as display: flex -->
<span live:loading live:target="Save,Cover">...</span>       <!-- only for these actions or properties -->
```

<a name="related-local-state"></a>

## Related local state

`live:dirty` shows an element while local state differs from the accepted server state. `live:target` limits it to specific properties (including nested paths). `live:offline` shows an element while the browser reports it is offline. Both support `.remove`, `.class`, `.class.remove`, and `.attr`:

```html
<span live:dirty live:target="Form.Title">Unsaved changes</span>
<button live:dirty.attr="disabled">Available when clean</button>
<span live:offline>Connection lost</span>
<button live:click="Delete(7)" live:confirm="Delete this post?">Delete</button>
```

`live:confirm` uses the browser's confirmation dialog before an action. Cancel prevents the action and the element's default behavior. Offline detection uses `navigator.onLine`; a server error still raises `live:error`. Failed updates retain local changes for the next explicit attempt; actions are not automatically retried.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
