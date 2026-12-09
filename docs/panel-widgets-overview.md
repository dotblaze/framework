# Widgets

Use widgets for dashboard summaries, charts, [calendars](panel-widgets-calendar-widgets.md), [media galleries](panel-widgets-media-widgets.md) or application-specific views. Register them in your panel provider.

Register widgets on the panel. The default dashboard shows them, ordered by `Sort`:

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
| `View` | A custom Blade view. The model is the widget. |

Spans are capped to the grid's columns at each breakpoint, so `"3"` in a 2-column grid becomes a full row.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
