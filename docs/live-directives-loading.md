# live:loading

Provide feedback while the component waits for an update. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Supported modifiers](#supported-modifiers)

<a name="usage-and-behavior"></a>

## Usage and behavior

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

<a name="supported-modifiers"></a>

## Supported modifiers

Display variants are `.flex`, `.inline`, `.inline-block`, `.block`, `.grid`, and `.table`. Class variants accept space-separated class names. `live:target="Save,Cover"` matches action/property names; it is not a per-record loading selector. Delay modifiers from Livewire are not implemented. Feedback never substitutes for server authorization or transaction safety.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
