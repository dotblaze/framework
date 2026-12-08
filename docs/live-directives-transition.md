# live:transition

Animate component DOM changes and show/hide transitions. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

Animate show/hide or elements entering/leaving a morphed view:

```html
<section live:show="Open" live:transition>Animated panel</section>
<p live:show="Saved" live:transition.opacity.300ms>Saved</p>
```

The default transition is a 150 ms fade and scale. `.opacity` uses fading only, `.in` limits animation to entering, `.out` limits it to leaving, and a duration such as `.300ms` or `.1s` overrides the default. The runtime respects `prefers-reduced-motion`. Use stable keys for repeated items; transitions do not replace identity tracking. This is a built-in animation, not the full Alpine class-based transition API. Avoid two animation systems controlling the same element.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
