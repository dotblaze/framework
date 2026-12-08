# live:current

Style a link when its pathname matches the current page. It also works outside component roots.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

Apply classes to navigation links matching the current URL. This directive also works **outside** Live components:

```html
<a href="/posts" live:navigate live:current="font-bold underline">Posts</a>
<a href="/posts" live:navigate live:current.exact="font-bold">Posts index only</a>
<a href="/" live:navigate live:current>Home</a>
```

The default class is `active`. Default matching uses pathname segments: `/posts` matches `/posts/7`, but not `/postscript`. `.exact` requires the same pathname. `/` only matches the root path. Query strings and fragments do not affect matching. Classes are refreshed after Live navigation and history changes; choose classes dedicated to the active state.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
