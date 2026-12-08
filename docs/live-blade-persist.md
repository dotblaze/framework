# @persist

**DotBlaze does not implement `@persist` regions.** Live navigation replaces the page body and destroys old components; it does not move persistent DOM islands between pages.

- [Persist data rather than DOM](#persist-data-rather-than-dom)
- [Server persistence](#server-persistence)
- [Navigation lifecycle](#navigation-lifecycle)

<a name="persist-data-rather-than-dom"></a>

## Persist data rather than DOM

For a small non-sensitive browser preference, Alpine’s bundled Persist plugin can restore a value:

```html
<div x-data="{ compact: $persist(false).as('docs.compact') }">
    <label><input type="checkbox" x-model="compact" /> Compact view</label>
    <p x-show="compact">Compact view selected.</p>
</div>
```

Include `Live.Scripts()` once; it provides Alpine and the Persist plugin. This stores client data in browser storage, not server-side state or an existing element. It does not preserve a video playback element, focus, or a component instance. Do not store secrets in local storage.

<a name="server-persistence"></a>

## Server persistence

Use an explicit `Session` or database operation when the preference belongs to the server. See [session-backed properties](live-attributes-session.md). Persisting a value and restoring it on `Mount()` is not an equivalent DOM-persistence lifecycle.

<a name="navigation-lifecycle"></a>

## Navigation lifecycle

Add `live:navigate` to same-origin links to fetch and display the next page without reloading the JavaScript runtime:

```html
<a href="/posts" live:navigate>Posts</a>
```

`Live.navigate("/posts")` does the same from JavaScript. Both pages need `{{ Live.Scripts() }}`. Navigation updates the title, head, body, CSRF token, and browser history. Back/Forward between pages fetches the destination again. Components, timers, uploads, and Alpine state on the previous page are cleaned up.

External scripts already loaded are reused; new external scripts and the destination's inline scripts run. Put one-time application initialization in an external script, and release page-specific global listeners or connections on `live:navigating`. `live:navigating` is a cancelable document event; `live:navigated` fires after the new page initializes. Both expose `detail.url`. Modifier-clicks, downloads, and links targeting another window retain normal browser behavior. External destinations, incompatible runtime versions, or failed HTML fetches use a normal page navigation.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
