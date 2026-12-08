# Chart widgets

Return chart labels and datasets together so every data point corresponds to the intended label.

Charts use Chart.js, included in the Panel bundle. Colors come from the
panel palette, and the charts follow dark mode.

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

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/custom-page-dark.png">
  <img src="images/panel/custom-page.png" alt="Custom Reports page with a filtered chart widget">
</picture>
