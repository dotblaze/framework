# Standalone widgets

Use [standalone setup](components.md) and register widget instances in the owning Live component:

```csharp
host.Widget("stats", new PostStats());
host.Widget("chart", new PostsChart());
```

```html
{{ await ComponentViews.Widget(Html, Model, "stats") }}
{{ await ComponentViews.Widget(Html, Model, "chart") }}
```

Reuse existing `StatsOverviewWidget`, `ChartWidget` or custom `Widget` classes. Custom widgets specify a logical Blade `View` and load their data in `Load()`. Query the current user's authorized records; rendering outside Panel does not supply tenant or panel context.

- `CanView()` is checked before each render/load, including lazy updates.
- Chart filters are independently named per widget and validated against `GetFilters()`.
- `PollingInterval` refreshes the owning Live component. It may therefore refresh other widgets on that same owner; use separate Live components when independent polling is required.
- `IsLazy` initially renders a placeholder. Visibility triggers an authorized server load using the registered widget name, never a browser-supplied CLR type.
- Alternatively render a whole ordinary Live component lazily with `Live.Render<T>(lazy: true)`.

Place widgets in the layout/grid appropriate to your ordinary page. Dashboard-specific column layout and panel account/info widgets requiring panel identity are not automatically supplied outside Panel. Chart rendering reuses the existing shared ECharts runtime and colors scoped to `.db-components`.

[Sample widgets](../samples/SampleApp/app/Live/StandaloneComponents.cs) reuse existing PostStats and PostsChart; [sample host](../samples/SampleApp/resources/views/home/Components.blade.html) also embeds an independent lazy component.

[StandaloneClockWidget](../samples/SampleApp/app/Live/StandaloneClockWidget.cs) and [its custom view](../samples/SampleApp/resources/views/components/clock.blade.html) demonstrate widget-level lazy loading, authorization and a 10-second polling interval on the advanced example.

`CalendarWidget` currently requires the Panel Live widget host; it is not supported by the standalone widget host. See [Calendar widgets](panel-widgets-calendar-widgets.md).

`MediaWidget` works in the standalone host as well as Panel. Register it with `host.Widget("media", new YourMediaWidget())`. Its gallery shares the viewer with `MediaEntry`; the dialog stays inside `.db-components` so scoped styles and dark mode apply. See [Media widgets](panel-widgets-media-widgets.md).
