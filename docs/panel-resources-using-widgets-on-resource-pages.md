# Using widgets on resource pages

Header and footer widget slots are available on custom panel pages. The generated CRUD page classes do not expose those slots. A reports page can show a resource chart and link back to its records.

```csharp
public sealed class Reports : DotBlaze.Panel.Pages.Page
{
    public override string? View => "/resources/views/panel/reports.cshtml";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(PostsChart)];
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [DotBlaze.Actions.Action.Make("posts").Label("Open posts").Url("/admin/posts")];
}
```

Register `panel.Pages(typeof(Reports))` in the provider. Scope the chart’s query to the same records as the resource. The sample Reports page uses this pattern.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/custom-page-dark.png">
  <img src="images/panel/custom-page.png" alt="Custom Reports page with a filtered chart widget">
</picture>
