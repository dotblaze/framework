# live:poll

Refresh a component or call an action at an interval. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Polling limits](#polling-limits)

<a name="usage-and-behavior"></a>

## Usage and behavior

```html
<div live:poll>...</div>                       <!-- $refresh every 2 seconds -->
<div live:poll.15s>...</div>
<div live:poll.5s="CheckStatus">...</div>     <!-- call an action -->
<div live:poll.10s.keep-alive>...</div>       <!-- also while the tab is in the background -->
```

Polling pauses while the browser tab is hidden. The sample's notification bell polls every 15 seconds.

<a name="polling-limits"></a>

## Polling limits

Only duration and `.keep-alive` are supported here; `.visible` is not a viewport-polling modifier. Do not add a second poll to the same region unnecessarily. Polling requests replay persistent middleware and count toward configured throttles. A timer is not a background job scheduler.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
