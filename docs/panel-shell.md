# Panel shell: widgets, notifications, navigation, pages and styling

The panel shell is everything around a resource page: the sidebar and topbar, the user menu, the dashboard and its
widgets, custom pages, toast and database notifications, and the colors, icons and CSS hooks that style them. The API
follows Filament's names, so most Filament examples carry over with C# syntax.

The working example is `samples/SampleApp/app/Providers/Panel/AdminPanelProvider.cs`, with widgets in
`app/Panel/Widgets` and pages in `app/Panel/Pages`.

Panel loads `panel.bundle.js` by default. Call `panel.UseEsm()` in your panel provider to load `panel.esm.js` as a module. Both include the UI components and widget libraries. The Panel layout loads Live separately.

## Widgets

Use widgets for dashboard summaries, charts or application-specific views. Register them in your panel provider. [Read the overview guide](panel-widgets-overview.md).

### Stats overview

Show totals or short trends as cards. Query the records the current user is allowed to see. [Read the stats overview widgets guide](panel-widgets-stats-overview-widgets.md).

### Chart widgets

Return chart labels and datasets together so every data point corresponds to the intended label. [Read the chart widgets guide](panel-widgets-chart-widgets.md).

### Account and info widgets

`AccountWidget` greets the user and shows their avatar and a sign-out button. `PanelInfoWidget` shows the panel's brand
and an optional `DocumentationUrl`. Both are opt-in: register them like any other widget.

### Custom widgets

Load data in a widget class and render it in an application view. Scope the query inside the widget to the intended user or tenant. [Read the custom widgets guide](panel-widgets-custom-widgets.md).

## Notifications

### Toasts

Send a transient message after a save or custom action. For an inbox that survives navigation, use [database notifications](panel-notifications-database-notifications.md). [Read the overview guide](panel-notifications-overview.md).

### Database notifications

Use the panel bell for messages a reader should be able to revisit or mark as read. [Read the database notifications guide](panel-notifications-database-notifications.md).

### Broadcast notifications

Enable broadcasting when a signed-in reader should receive a notification while their panel tab is open. Configure the application’s [broadcasting transport](broadcasting.md) first. [Read the broadcast notifications guide](panel-notifications-broadcast-notifications.md).

## Navigation

### Groups and items

Organize resources and custom links in the panel sidebar. [Read the organizing navigation guide](panel-navigation-overview.md).

### Resource navigation

Organize resources and custom links in the panel sidebar. [Read the resource navigation guide](panel-navigation-overview.md).

### Sidebar, top navigation and breadcrumbs

Organize resources and custom links in the panel sidebar. [Read the navigation overview guide](panel-navigation-overview.md).

### User menu

Add account links and choose how the panel displays the signed-in user. [Read the user menu guide](panel-navigation-user-menu.md).

## Custom pages

Register a page for work that spans several resources, such as a report. Give it a view, permission check and navigation position. [Read the custom pages guide](panel-navigation-custom-pages.md).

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

Choose a primary palette for buttons and links, and semantic palettes for feedback. [Read the colors guide](panel-styling-colors.md).

### Dark mode, theme and font

Configure the panel’s theme, font, brand assets and content width in the provider. The theme setting applies to the shell and resource pages. [Read the styling overview guide](panel-styling-overview.md).

### Brand, favicon and content width

Configure the panel’s theme, font, brand assets and content width in the provider. The theme setting applies to the shell and resource pages. [Read the brand and content width guide](panel-styling-overview.md).

### Icons

Customize the icons used by the panel shell from a single provider. [Read the icons guide](panel-styling-icons.md).

### CSS hooks

Load an application stylesheet after the panel stylesheet, then target the markup’s public classes. [Read the css hooks guide](panel-styling-css-hooks.md).

### Render hooks

Use a render hook to insert markup at a defined point in the shell. Register the callback in the panel provider. Keep user-supplied values encoded. [Read the render hooks guide](panel-advanced-render-hooks.md).

## Tests

`tests/SampleApp.Tests/PanelShellTest.cs` covers the option checks, widget spans, notification cleaning, the layout,
custom pages, chart filters and database notifications. `tests/Browser/panel.shell.e2e.js` exercises the theme switcher,
navigation groups, sidebar collapse, the mobile drawer, the user menu, a custom page, chart filters, toasts and the
notification slide-over in Chromium.
