# Lazy Loading

Defer constructing a slow component until its placeholder becomes visible.

- [Usage](#usage)

<a name="usage"></a>

## Usage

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
