# Custom pages

Register a page for work that spans several resources, such as a report. Give it a view, permission check and navigation position.

Use a logical Blade view name: `panel.reports` or `panel/reports` resolves to `resources/views/panel/reports.blade.html`. Do not include the view root or file extension.

```csharp
public sealed class Reports : DotBlaze.Panel.Pages.Page
{
    public override string? Subheading => "How your writing is going";
    public override string? NavigationIcon => "heroicon-o-chart-bar";
    public override string? NavigationGroup => "Insights";
    public override string? View => "panel.reports";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(PostsChart)];
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [DotBlaze.Actions.Action.Make("posts").Label("Open posts").Url("/admin/posts")];

    public int Words { get; private set; }
    public override async Task Mount() => Words = await CountWords();
    public override async Task<bool> CanAccess() => await Gate.Allows("view-reports");
}

panel.Pages(typeof(Reports));
// or
panel.DiscoverPages(typeof(Program).Assembly, "App.Panel.Pages");
```

The page is served at `/{panel}/{slug}`, and the slug defaults to the kebab-cased class name (`reports`). `Title` defaults
to the class name in words. The view's model is a `PageView`, and `Model.Page` is your page instance. Live components
can be rendered inside the view. Pages can also set `GetFooterWidgets()`, `GetHeaderWidgetsColumns()`,
`GetBreadcrumbs()` and `MaxContentWidth`. A page whose `CanAccess()` returns false responds 403 and is left out of the
navigation.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/custom-page-dark.png">
  <img src="images/panel/custom-page.png" alt="Custom Reports page with a filtered chart widget">
</picture>
