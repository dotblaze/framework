# Custom widgets

Load data in a widget class and render it in an application view. Scope the query inside the widget to the intended user or tenant.

Subclass `Widget` and give it a view:

```csharp
public sealed class LatestPosts : Widget
{
    public override string? Heading => "Latest posts";
    public override string ColumnSpan => "full";
    public override string? PollingInterval => "30s";
    public override string? View => "/resources/views/panel/latest-posts.cshtml";
    public IReadOnlyList<Post> Posts { get; private set; } = [];
    public override async Task Load() => Posts = (await Post.Latest().Take(5).Get()).ToList();
}
```

Wrap the view in `<section class="fi-wi fi-section card">` to match the built-in widgets.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
