# live:navigate

Navigate between same-origin pages without restarting the JavaScript runtime. It also works outside component roots.

- [Usage and behavior](#usage-and-behavior)
- [Outside a component](#outside-a-component)

<a name="usage-and-behavior"></a>

## Usage and behavior

Add `live:navigate` to same-origin links to fetch and display the next page without reloading the JavaScript runtime:

```html
<a href="/posts" live:navigate>Posts</a>
```

`Live.navigate("/posts")` does the same from JavaScript. Both pages need `{{ Live.Scripts() }}`. Navigation updates the title, head, body, CSRF token, and browser history. Back/Forward between pages fetches the destination again. Components, timers, uploads, and Alpine state on the previous page are cleaned up.

External scripts already loaded are reused; new external scripts and the destination's inline scripts run. Put one-time application initialization in an external script, and release page-specific global listeners or connections on `live:navigating`. `live:navigating` is a cancelable document event; `live:navigated` fires after the new page initializes. Both expose `detail.url`. Modifier-clicks, downloads, and links targeting another window retain normal browser behavior. External destinations, incompatible runtime versions, or failed HTML fetches use a normal page navigation.

<a name="outside-a-component"></a>

## Outside a component

Navigation links do not need a Live component owner. Both pages must load compatible Live runtime scripts. It does not preserve arbitrary DOM nodes or provide an `@persist` region API.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
