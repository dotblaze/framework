# @placeholder

Use `@placeholder ... @endplaceholder` directly inside a lazy, deferred, or skipped [`@island`](live-blade-island.md):

```html
@island(name: 'stats', lazy: true)
    @placeholder
        <p role="status" style="min-height:4rem">Loading statistics…</p>
    @endplaceholder
    <p>{{ Model.Total }}</p>
@endisland
```

The placeholder renders instead of the island body until the island loads. It shares the component's model and uses normal Blade HTML escaping. Only one placeholder is allowed per island.

For a whole lazy **component**, continue to override the C# `Placeholder()` method; that is separate from an island placeholder.

- [Lazy placeholder](#lazy-placeholder)
- [Accessible placeholder](#accessible-placeholder)

<a name="lazy-placeholder"></a>

## Lazy placeholder

A slow component can render a placeholder first and load when that placeholder enters the viewport:

```html
{{ await Live.Render<PostStats>(lazy: true) }}
```

```csharp
public class PostStats : LiveComponent
{
    public int Posts { get; set; }

    public override async Task Mount() => Posts = await Post.Query().Count();

    public override string Placeholder() => "<p>Loading stats…</p>";
}
```

`Mount()` runs in the follow-up request, not during the page render. The placeholder must have one root element. Give it enough size for the browser to observe it. Each lazy component loads once; removing it before it is visible cancels observation.

<a name="accessible-placeholder"></a>

## Accessible placeholder

```csharp
public override string Placeholder() =>
    """<section aria-busy="true" aria-label="Loading statistics" style="min-height:6rem">Loading statistics…</section>""";
```

The method returns HTML, so never concatenate untrusted input without HTML encoding. Use one visible root element with sufficient size for intersection observation. The placeholder is replaced when the server constructs the real component. It is distinct from the HTML input `placeholder` attribute and from a loading indicator during later actions.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
