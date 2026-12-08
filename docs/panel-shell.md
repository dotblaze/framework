# Panel shell: widgets, notifications, navigation, pages and styling

The panel shell is everything around a resource page: the sidebar and topbar, the user menu, the dashboard and its
widgets, custom pages, toast and database notifications, and the colors, icons and CSS hooks that style them. The API
follows Filament's names, so most Filament examples carry over with C# syntax.

The working example is `samples/SampleApp/app/Providers/Panel/AdminPanelProvider.cs`, with widgets in
`app/Panel/Widgets` and pages in `app/Panel/Pages`.

Panel loads `panel.bundle.js` by default. Call `panel.UseEsm()` in your panel provider to load `panel.esm.js` as a module. Both include the UI components and widget libraries. The Panel layout loads Live separately.

## Widgets

Register widgets on the panel. The default dashboard shows them, ordered by `Sort`:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard with stats overview, line and doughnut chart widgets and a custom widget">
</picture>

```csharp
panel.Widgets(typeof(AccountWidget), typeof(PanelInfoWidget), typeof(PostStats), typeof(PostsChart));
// or discover every widget in a namespace
panel.DiscoverWidgets(typeof(Program).Assembly, "App.Panel.Widgets");
```

Every widget derives from `DotBlaze.Widgets.Widget` and can override these members:

| Member | Purpose |
| --- | --- |
| `Sort` | Order on the dashboard. |
| `ColumnSpan` | `"1"` to `"12"` or `"full"`. A single span other than 1 applies from `md` up, so widgets stack on phones. |
| `ColumnSpans` | Responsive spans, e.g. `{ ["default"] = "full", ["lg"] = "2" }`. Breakpoints are `default`, `sm`, `md`, `lg`, `xl` and `2xl`. |
| `PollingInterval` | `"10s"` or `"500ms"`. The widget reloads through Live on that interval. |
| `IsLazy` | Renders a placeholder first and loads the widget after the page. |
| `CanView()` | Hides the widget. This check is repeated on every live update. |
| `Load()` | Loads data before rendering. |
| `View` | A custom Razor or Blade view. The model is the widget. |

Spans are capped to the grid's columns at each breakpoint, so `"3"` in a 2-column grid becomes a full row.

### Stats overview

```csharp
public sealed class PostStats : StatsOverviewWidget
{
    public override async Task<IReadOnlyList<Stat>> GetStats() =>
    [
        Stat.Make("Posts", await Post.Count()).Description("3 this week").DescriptionIcon("heroicon-m-arrow-trending-up")
            .Color("success").Chart(1, 3, 2, 5, 4),
        Stat.Make("Drafts", 2).Url("/admin/posts"),
    ];
}
```

The number of cards per row is 3 or 4, picked from the number of stats as Filament does. Override `Columns` to fix it.
`ExtraAttributes(...)` adds attributes to a card. Event handler (`on*`) attributes are rejected.

### Chart widgets

Charts use Chart.js, included in the Panel bundle. Colors come from the
panel palette, and the charts follow dark mode.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/custom-page-dark.png">
  <img src="images/panel/custom-page.png" alt="Custom Reports page with a filtered chart widget">
</picture>

```csharp
public sealed class PostsChart : ChartWidget
{
    public override string? Heading => "Posts created";
    public override string Type => ChartType.Line;          // Bar, Pie, Doughnut, PolarArea, Radar, Scatter, Bubble
    public override string Color => "primary";
    public override string? MaxHeight => "260px";

    public override IReadOnlyDictionary<string, string>? GetFilters() =>
        new Dictionary<string, string> { ["week"] = "Last 7 days", ["month"] = "Last 30 days" };

    protected override Task<ChartData> GetDataAsync() => Task.FromResult(ChartData.Make(
        ["Mon", "Tue", "Wed"],
        ChartDataset.Make("Posts", 1, 4, 2).Set("fill", true).Set("tension", 0.35)));

    public override object? GetOptions() => new { plugins = new { legend = new { display = false } } };
}
```

`Filter` holds the selected filter key. A value that is not in `GetFilters()` falls back to `DefaultFilter`. Override
`GetData()` instead of `GetDataAsync()` for synchronous data. `ChartDataset.Color("success")` picks a palette color for a dataset.

### Account and info widgets

`AccountWidget` greets the user and shows their avatar and a sign-out button. `PanelInfoWidget` shows the panel's brand
and an optional `DocumentationUrl`. Both are opt-in: register them like any other widget.

### Custom widgets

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

## Notifications

### Toasts

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/toast-dark.png">
  <img src="images/panel/toast.png" alt="A toast notification after an action">
</picture>

```csharp
using DotBlaze.Notifications;

Notification.Make().Title("Saved").Body("The post was published.").Success().Send();
Notification.Make().Title("Heads up").Warning().Persistent()
    .Actions(NotificationAction.Make("view").Label("View").Url("/admin/posts/1").Button())
    .Send();
```

`Send()` flashes the toast for the next page load or Live response. Status helpers are `Success()`, `Danger()`,
`Warning()` and `Info()`. You can also set `Icon`, `IconColor`, `Color`, `Duration(ms)`, `Seconds(n)` and `Persistent()`.
The old `TempData["panel.status"]` (with `panel.status-type`) still shows a toast.

To show a toast from a Live component without a reload, dispatch the browser event:

```csharp
Dispatch(Notification.BrowserEvent, Notification.Make().Title("Done").Success().ToArray());
```

Action URLs must be relative or `http(s)`. Data from the client is cleaned by `Notification.FromArray`.

### Database notifications

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/database-notifications-dark.png">
  <img src="images/panel/database-notifications.png" alt="Database notifications slide-over with unread badge, actions and mark-as-read">
</picture>

```csharp
panel.DatabaseNotifications().DatabaseNotificationsPolling("30s");   // null turns polling off

Notification.Make().Title("Report ready").Warning()
    .Actions(NotificationAction.Make("open").Label("Open").Url("/admin/reports").MarkAsRead())
    .SendToDatabase(user);
```

The topbar shows a bell with the unread count. It opens a slide-over where the user can open, mark as read or unread,
remove, "Mark all as read" and "Clear". The user model must implement `INotifiable` and have the `notifications` table
(see [Notifications](notifications.md)). Each user only sees and changes their own notifications. Call
`Dispatch("panel-database-notifications-sent")` to refresh the bell at once.

### Broadcast notifications

```csharp
panel.BroadcastNotifications();                           // uses /build/signalr.js
Notification.Make().Title("Export finished").Broadcast(user);
```

Broadcast notifications appear as toasts in the user's open tabs, through the framework's broadcasting
(`DotBlazeEcho.notification`), and refresh the bell.

## Navigation

### Groups and items

Resources and pages are listed in the sidebar automatically. Groups appear in the order you declare them:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/navigation-groups-dark.png">
  <img src="images/panel/navigation-groups.png" alt="Collapsible navigation groups with icons and a badge">
</picture>

```csharp
panel.NavigationGroups(
        NavigationGroup.Make("Insights").Icon("heroicon-o-chart-bar"),
        NavigationGroup.Make("Help").Collapsed(),
        "Settings")                                   // a plain label works too
    .NavigationItems(
        NavigationItem.Make("Docs").Url("https://example.com/docs", openInNewTab: true)
            .Icon("heroicon-o-book-open").Group("Help").Sort(1).Badge("New", "success"));
```

Groups are collapsible by default, and their state is remembered in the browser. Use `CollapsibleNavigationGroups(false)`
to turn that off. Navigation item URLs must be relative or `http(s)`.

### Resource navigation

```csharp
public override string? NavigationIcon => "heroicon-o-document-text";
public override string? ActiveNavigationIcon => "heroicon-s-document-text";
public override string? NavigationGroup => "Content";
public override int NavigationSort => 1;
public override string NavigationLabel => "Articles";
public override async Task<string?> GetNavigationBadge() => (await Post.Where(p => p.Draft).Count()).ToString();
public override string? NavigationBadgeColor => "warning";
public override bool ShouldRegisterNavigation => true;
```

The same members exist on custom pages.

### Sidebar, top navigation and breadcrumbs

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/sidebar-collapsed-dark.png">
  <img src="images/panel/sidebar-collapsed.png" alt="Sidebar collapsed to icons">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/mobile-drawer-dark.png">
  <img src="images/panel/mobile-drawer.png" alt="Sidebar as a drawer on a phone">
</picture>

```csharp
panel.SidebarCollapsibleOnDesktop()        // collapse to icons; the state is remembered
     .SidebarFullyCollapsibleOnDesktop()   // or hide the sidebar completely
     .SidebarWidth("18rem").CollapsedSidebarWidth("4.5rem")
     .TopNavigation()                      // horizontal navigation in the topbar instead of a sidebar
     .Breadcrumbs(false)
     .Navigation(false);                   // no navigation at all
```

Under 1024px the sidebar becomes a drawer, opened with the "Open sidebar" button.

### User menu

The user menu shows the avatar, the user's name, a theme switcher (light, dark, system), the profile link, your items
and "Sign out":

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/user-menu-dark.png">
  <img src="images/panel/user-menu.png" alt="User menu with theme switcher and sign out">
</picture>

```csharp
panel.Profile("/settings")
     .UserMenuItems(MenuItem.Make().Label("Settings").Url("/settings").Icon("heroicon-o-cog-6-tooth"))
     .UserMenuItems(new Dictionary<string, MenuItem> { ["logout"] = MenuItem.Make().Label("Log out") })
     .LogoutUrl("/logout")
     .UserAvatarUsing(user => ((User)user).AvatarUrl);
```

The avatar comes from `UserAvatarUsing`, then `IHasAvatar.GetAvatarUrl()`, and finally the user's initials. The name
comes from `IHasName.GetPanelName()`, then a `Name` property, then `Email`. Sign out posts an antiforgery token to the panel logout route when `.Login()` is enabled. Other panels use the application's named `logout` route. An explicit sign-out URL takes priority.

## Custom pages

```csharp
public sealed class Reports : DotBlaze.Panel.Pages.Page
{
    public override string? Subheading => "How your writing is going";
    public override string? NavigationIcon => "heroicon-o-chart-bar";
    public override string? NavigationGroup => "Insights";
    public override string? View => "/resources/views/panel/reports.cshtml";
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

### Custom dashboard

The dashboard is a page too. Subclass `Dashboard` and register it with `Pages(...)`:

```csharp
public sealed class Dashboard : DotBlaze.Panel.Pages.Dashboard
{
    public override string Title => "Overview";
    public override IReadOnlyList<Type> GetWidgets() => [typeof(PostStats), typeof(PostsChart)];
    public override WidgetColumns GetColumns() => WidgetColumns.Responsive(new Dictionary<string, int> { ["md"] = 2, ["xl"] = 3 });
}
```

## Styling

### Colors

```csharp
panel.Colors(new { primary = Color.Indigo, gray = Color.Zinc, danger = "#e11d48" });
```

Each color can be a palette from `DotBlaze.Support.Colors.Color` or any CSS color, from which shades 50 to 950 are
derived. Every color becomes the `--{color}-{shade}` variables and a `.fi-color-{color}` class. `PrimaryColor("#6366f1")`
still works.

### Dark mode, theme and font

```csharp
panel.DarkMode()                     // adds the theme switcher; the choice is stored in localStorage["theme"]
     .DefaultThemeMode("system")     // "light", "dark" or "system"
     .Theme("/css/admin-theme.css")  // an extra stylesheet loaded after the panel's
     .Font("Inter");
```

Dark mode puts the `dark` class on `<html>`. Write dark rules as `:where(.dark) .my-class { ... }` so they do not out-rank
your light rules. The surface variables (`--fi-body-bg`, `--fi-surface`, `--fi-surface-hover`, `--fi-text`,
`--fi-text-muted`, `--fi-divider`) already switch with the theme.

### Brand, favicon and content width

```csharp
panel.BrandName("Acme").BrandLogo("/img/logo.svg").DarkModeBrandLogo("/img/logo-dark.svg").BrandLogoHeight("2rem")
     .Favicon("/favicon.png")
     .MaxContentWidth("full");       // xs … 7xl (default), full, screen-sm … screen-2xl or screen
```

### Icons

Override any built-in icon by its alias:

```csharp
panel.Icons(new Dictionary<string, string>
{
    [PanelIconAlias.SidebarCollapseButton] = "heroicon-o-chevron-double-left",
    [PanelIconAlias.TopbarOpenDatabaseNotificationsButton] = "heroicon-o-inbox",
});
```

The aliases are in `DotBlaze.Panel.PanelIconAlias`. They cover sidebar, topbar, user menu, theme switcher and
notification icons.

### CSS hooks

The markup uses Filament's `fi-*` classes, so you can restyle the panel from a theme stylesheet. The main hooks are:
`fi-body`, `fi-layout`, `fi-sidebar`, `fi-sidebar-nav`, `fi-sidebar-group`, `fi-sidebar-item`, `fi-sidebar-item-badge`,
`fi-topbar`, `fi-main`, `fi-page`, `fi-header`, `fi-header-heading`, `fi-breadcrumbs`, `fi-user-menu`,
`fi-theme-switcher`, `fi-wi`, `fi-wi-stats-overview`, `fi-wi-chart`, `fi-wi-account`, `fi-no` (toasts),
`fi-no-notification`, `fi-topbar-database-notifications`, `fi-badge` and `fi-avatar`. Body modifiers include
`fi-body-has-top-navigation` and `fi-sidebar-collapsed`.

### Render hooks

```csharp
panel.RenderHook(PanelsRenderHook.TopbarEnd, () => new HtmlString("<span class=\"env\">staging</span>"));
```

Available hooks: `HeadStart`, `HeadEnd`, `BodyStart`, `BodyEnd`, `SidebarNavStart`, `SidebarNavEnd`, `SidebarFooter`,
`TopbarStart`, `TopbarEnd`, `UserMenuBefore`, `UserMenuAfter`, `UserMenuProfileBefore`, `UserMenuProfileAfter`,
`GlobalSearchBefore`, `GlobalSearch`, `GlobalSearchAfter`, `DatabaseNotificationsBefore`, `ContentStart`, `ContentEnd`,
`PageStart`, `PageEnd`, `PageHeaderActionsBefore`, `PageHeaderActionsAfter`, `PageHeaderWidgetsBefore`,
`PageHeaderWidgetsAfter`, `PageFooterWidgetsBefore`, `PageFooterWidgetsAfter` and `FooterStart`.

## Tests

`tests/SampleApp.Tests/PanelShellTest.cs` covers the option checks, widget spans, notification cleaning, the layout,
custom pages, chart filters and database notifications. `tests/Browser/panel.shell.e2e.js` exercises the theme switcher,
navigation groups, sidebar collapse, the mobile drawer, the user menu, a custom page, chart filters, toasts and the
notification slide-over in Chromium.
