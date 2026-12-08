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

## Dynamic URLs

Override `Slug` with a literal prefix followed by required named parameters. Multiple parameters and literal segments can be mixed:

```csharp
using Microsoft.AspNetCore.Http;

public sealed class SalesReport(IHttpContextAccessor accessor) : DotBlaze.Panel.Pages.Page
{
    public override string Slug => "laporan-penjualan/{department}/detail/{id}";
    public string Department { get; private set; } = "";
    public string ReportId { get; private set; } = "";

    public override Task Mount()
    {
        var values = accessor.HttpContext!.Request.RouteValues;
        Department = values["department"]!.ToString()!;
        ReportId = values["id"]!.ToString()!;
        // Validate these values and load only data the current user may access.
        return Task.CompletedTask;
    }
}
```

With `panel.Pages(typeof(SalesReport))`, this matches `/admin/laporan-penjualan/sales/detail/42`.
For a single parameter, use `"laporan-penjualan/{department}"` instead. Parameters are also available
in `CanAccess()`, which runs before `Mount()`; read route values there directly when authorizing a specific report.
There is no automatic model binding or parameterized `Mount()` overload.

Parameterized pages are omitted from automatic sidebar navigation because their links need concrete values.
Link to them from a page/action, or add an explicit `NavigationItem`. The existing named-route helper encodes values:

```csharp
URL.Route("panel.admin.page-laporan-penjualan/{department}/detail/{id}",
    new { department = "sales", id = 42 }, absolute: false);
```

### Optional final parameter

One optional parameter is supported at the end of the slug:

```csharp
public override string Slug => "laporan-penjualan/{department}/detail/{id?}";
```

Both `/admin/laporan-penjualan/sales/detail` and `/admin/laporan-penjualan/sales/detail/42` match.
Read the optional value with `accessor.HttpContext!.Request.RouteValues["id"]?.ToString()`;
it is `null` when omitted, so handle that case before loading a record.

```csharp
URL.Route("panel.admin.page-laporan-penjualan/{department}/detail/{id?}",
    new { department = "sales" }, absolute: false);
// /admin/laporan-penjualan/sales/detail
```

Include `id` in the route values to generate the detail URL. Pages with optional parameters remain excluded
from automatic sidebar navigation. Optional parameters in the middle and multiple optional parameters are rejected.

Literal segments use lowercase letters, digits and hyphens, starting with a letter. Parameter names start with a
letter and may contain letters, digits and underscores. Parameters must be unique (case-insensitive).
Catch-alls and inline constraints are not supported. The first segment must be a literal
and cannot reuse a resource, account route or `assets` prefix. Routing names `controller`, `action`, `area`,
`dotblaze_controller` and `tenant` are reserved. Equivalent patterns such as `reports/{id}` and `reports/{name}`
cannot both be registered. Literal routes such as `reports/summary` take precedence over `reports/{id}`.
Resource routes are unchanged.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/custom-page-dark.png">
  <img src="images/panel/custom-page.png" alt="Custom Reports page with a filtered chart widget">
</picture>
