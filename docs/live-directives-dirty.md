# live:dirty

Show when local edits differ from the last accepted server state. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Deferred edit example](#deferred-edit-example)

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

<a name="deferred-edit-example"></a>

## Deferred edit example

```html
<label for="draft-title">Title</label>
<input id="draft-title" live:model="Title" />
<span live:dirty live:target="Title">Unsaved title</span>
<button type="button" live:click="Save">Save</button>
```

`Title` is a public string property and `Save` is your authorized persistence action. Dirty compares client state with accepted snapshot state—not necessarily database state. A successful non-saving action can accept state too.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
