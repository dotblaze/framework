# Chart widgets

Built-in `ChartWidget` and `<ui:chart>` use **Apache ECharts 6.1**. Chart.js is no longer included or exposed as `window.Chart` by the framework. To continue using Chart.js independently, see the [custom Chart.js page](panel-custom-chartjs.md).

```csharp
public sealed class OrdersChart : ChartWidget
{
    public override string? Heading => "Orders";
    public override string Type => ChartType.Area;
    public override string? MaxHeight => "320px";
    public override IReadOnlyDictionary<string, string>? GetFilters() =>
        new Dictionary<string, string> { ["week"] = "Last 7 days", ["month"] = "Last 30 days" };
    protected override ChartData GetData() => ChartData.Make(
        ["Mon", "Tue", "Wed"], ChartDataset.Make("Orders", 12, 18, 15).Set("smooth", true));
    public override object? GetOptions() => new { yAxis = new { name = "Orders" } };
}
```

`Filter` holds the selected filter key. Unknown values fall back to `DefaultFilter`. Use `GetDataAsync()` for authorized database queries. Registration, `CanView()`, lazy loading, polling, responsive widget spans, and standalone hosts remain unchanged. A data table accompanies every widget; tooltips render as text. Charts resize when their container changes size and are disposed when removed by Live.

## Supported families and data

`ChartData.Make(labels, datasets...)` and `ChartDataset.Make(name, values...)` remain the input API. Structured data uses the `IEnumerable<object?>` overload, for example `ChartDataset.Make("Price", new object?[] { new[] { 20, 24, 18, 26 } }.AsEnumerable())`.

| ChartType | Values in each dataset |
| --- | --- |
| `Area`, `Line` | Numbers or null gaps; area is a line with a light fill. |
| `Bar` | Numbers, horizontal bars. |
| `Column` | Numbers, vertical bars. |
| `Boxplot` | `[min, q1, median, q3, max]`, ascending. Outliers can be a separate custom scatter series. |
| `Bubble` | `[x,y,r]` or `{x,y,r}`; radius is displayed in pixels, capped at 50. |
| `Candlestick` | `[open, close, low, high]`. Hollow/filled candles distinguish direction without color alone. |
| `Donut` | Nonnegative numbers; `Doughnut` remains an alias. |
| `Heatmap` | `[xIndex,yIndex,value]`; `labels` provides X categories, `GetOptions().yAxis.data` provides Y categories. |
| `MixedLineAndColumn` | Numeric datasets; `.Set("type", "bar")` or `.Set("type", "line")`, on one shared value axis. |
| `Pie` | Nonnegative numbers, category labels identify slices. |
| `PolarArea` | Nonnegative numbers rendered as equal-angle rose sectors, radius encodes magnitude. |
| `Radar` | Numbers; labels name the indicators. Override `radar.indicator` for fixed comparison bounds. |
| `Radialbar` | Percentages 0–100, displayed as circular bars. Labels name the categories. |
| `RangeArea` | `[categoryIndex,low,high]` or `{x,low,high}` ordered by increasing category index. Linear band segments support negative bounds. |
| `Scatter` | `[x,y]` or `{x,y}`. |
| `Sunburst`, `Treemap` | Hierarchy nodes `{name,value?,children?}` with nonnegative values. |
| `TimelineRangeBars` | `[categoryIndex,start,end]` or `{x,start,end}`, increasing numeric endpoints. Use hours/offsets or Unix milliseconds with `xAxis.type = "time"`. |
| `Funnel` | Nonnegative stage values; label order is preserved, not sorted by value. |

See **Showcase → Charts** at `/admin/charts` for all 20 families and their table data. `RangeArea` and `TimelineRangeBars` use custom ECharts marks; `PolarArea` and `Radialbar` use native rose/polar configuration rather than external plugins.

## Options, colors and accessibility

`GetOptions()` is a plain JSON-compatible **ECharts option object**. `ChartDataset.Set()` supplies **ECharts series options**, e.g. `smooth`, `stack`, `lineStyle`, `itemStyle`, `areaStyle`. Functions are not serialized from C#; custom JavaScript renderers belong in a custom page.

Text/surfaces/grid follow the active theme and dark mode. Default series colors use separate validated light/dark categorical palettes with symbols/line patterns, stable names across filtering, legends for multiple series, and direct endpoint labels for up to four line series. `.Color("primary")` on the widget or `.Color("info")` on a dataset opts into an application palette token; application overrides need their own contrast checks. The accessible table remains available for every chart. Forced-colors enables ECharts decals.

Up to eight datasets and 10,000 points per dataset are supported. Scatter/bubble is capped at three datasets for distinguishable all-pairs colors. A chart instance keeps at most eight named color identities; split unrelated datasets into separate charts rather than recycling hues. Changing the chart family starts a new identity palette.

## Migrating from Chart.js

This is a renderer/API migration, not a drop-in replacement for every Chart.js option:

- `ChartType.Bar` is now **horizontal**. Change previous vertical bar widgets to `ChartType.Column`. The older `<ui:chart type="bar">` deliberately retains its vertical orientation.
- `ChartType.Doughnut` still works; `Donut` is the preferred spelling.
- Labels, numeric data, scatter/bubble objects, filters and widget registration are preserved.
- Basic dataset `fill`, `tension`, `borderColor`, and `backgroundColor` are translated for simple existing datasets. Migrate to `areaStyle`, `smooth`, `lineStyle.color`, and `itemStyle.color` for new code.
- Chart.js `options.plugins` and `options.scales` fail with an explicit migration message. Replace them with ECharts `legend`, `tooltip`, `xAxis`, and `yAxis`. Other advanced options/plugins must be migrated explicitly, not silently assumed equivalent.
- Use `DotBlazeCharts.get(hostElement).getOption()` for inspection instead of `Chart.getChart(canvas)`. The host has `data-chart-host`; ECharts owns its generated canvas.
- No default `window.Chart` global remains. Applications that need Chart.js must import it themselves; the [custom example](panel-custom-chartjs.md) demonstrates local, page-only loading.

Deploy the widget assembly/templates and matching generated assets together. Config JSON includes `renderer: "echarts"`; mismatched new clients reject old config with a reload message. Keep the previous release's assemblies and assets together for rollback. This migration changes no stored application data and needs no database migration.

## Verification

Run `node tests/Browser/charts.options.js` for option/data guards. With SampleApp running, set `BASE_URL` and `SERVER_LOG` and run `node tests/Browser/panel.charts.e2e.js`. It registers a fresh test account, switches all types through Live, verifies rendered marks/data tables, themes, resize/disposal, standalone widgets, and the independent Chart.js page. Do not target production.
