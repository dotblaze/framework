# Lazy Components

**DotBlaze has no `[Lazy]` attribute.** Lazy loading is selected where a component is rendered: use the tag's `lazy` attribute or the `lazy: true` argument to `Live.Render`.

- [Render Lazily](#render-lazily)
- [Supply a Placeholder](#supply-a-placeholder)
- [Lifecycle and Limits](#lifecycle-and-limits)
- [Related Documentation](#related-documentation)

<a name="render-lazily"></a>
## Render Lazily

```html
<live:post-stats lazy />
```

Equivalent Blade helper:

```html
{{ await Live.Render<PostStats>(lazy: true) }}
```

In Blade, the helper can be written as `{{ await Live.Render<PostStats>(lazy: true) }}`. Parameters and stable child keys can be supplied normally.

<a name="supply-a-placeholder"></a>
## Supply a Placeholder

```csharp
public class PostStats : LiveComponent
{
    public int Count { get; set; }

    public override async Task Mount()
    {
        await Gate.Authorize("view-post-count"); // Application-defined ability.
        Count = await Post.Query().Count();
    }

    public override string Placeholder() =>
        "<section role=\"status\" aria-label=\"Loading post count\">Loading…</section>";
}
```

```html
@model PostStats
<section><p>Posts: {{ Model.Count }}</p></section>
```

The placeholder must have one root element and enough dimensions to intersect the viewport. Keep the root tag consistent with the loaded view for predictable DOM behavior. `Placeholder()` returns HTML, not a template path: HTML-encode any untrusted dynamic content yourself.

<a name="lifecycle-and-limits"></a>
## Lifecycle and Limits

On the initial page request, properties are assigned, `Boot()` runs, URL state is applied, and the placeholder is rendered; `Dehydrate()` and snapshot creation still happen. `Mount()` and `Rendering()` are postponed until the lazy load request. Put expensive initial work in `Mount()`, not `Boot()`.

The browser observes the placeholder and requests loading when it becomes visible. Removing it before visibility cancels observation. A load follows the ordinary signed-snapshot and persistent-middleware checks. Once loaded, later updates use the normal component lifecycle.

Lazy loading needs JavaScript and viewport observation. It is not server-side background work, a cache, or an isolation guarantee. No `[Lazy]` defaults, `on-load` mode, or per-component lazy batching options are provided. For an immediate post-render action, use `live:init` instead.

<a name="related-documentation"></a>
## Related Documentation

[Lazy loading](live.md#lazy-loading) · [Initialization](live.md#init-and-intersect) · [Placeholder guide](live-blade-placeholder.md) · [Lifecycle hooks](live.md#lifecycle-hooks)
