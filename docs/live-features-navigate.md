# Navigate

Opt ordinary links into same-origin page navigation while retaining the JavaScript runtime. This differs from a component update.

- [Usage](#usage)

<a name="usage"></a>

## Usage

Add `live:navigate` to same-origin links to fetch and display the next page without reloading the JavaScript runtime:

```html
<a href="/posts" live:navigate>Posts</a>
```

`Live.navigate("/posts")` does the same from JavaScript. Both pages need `{{ Live.Scripts() }}`. Navigation updates the title, head, body, CSRF token, and browser history. Back/Forward between pages fetches the destination again. Components, timers, uploads, and Alpine state on the previous page are cleaned up.

External scripts already loaded are reused; new external scripts and the destination's inline scripts run. Put one-time application initialization in an external script, and release page-specific global listeners or connections on `live:navigating`. `live:navigating` is a cancelable document event; `live:navigated` fires after the new page initializes. Both expose `detail.url`. Modifier-clicks, downloads, and links targeting another window retain normal browser behavior. External destinations, incompatible runtime versions, or failed HTML fetches use a normal page navigation.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
