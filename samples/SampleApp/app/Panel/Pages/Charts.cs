using DotBlaze.Panel.Pages;
using DotBlaze.Widgets;

namespace SampleApp.Panel.Pages;

/// <summary>A catalog of the supported ECharts families, using the same public ChartWidget API.</summary>
public sealed class Charts : Page
{
    public override string? NavigationGroup => "Showcase";
    public override string? NavigationIcon => "heroicon-o-chart-bar";
    public override string? Subheading => "ECharts examples: open each data table to inspect its input shape.";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(ChartCatalog)];
}

public sealed class ChartCatalog : ChartWidget
{
    public override string? Heading => "Chart types";
    public override string ColumnSpan => "full";
    public override string? MaxHeight => "440px";
    public override string Type => Filter ?? ChartType.Area;
    public override string? DefaultFilter => ChartType.Area;
    public override IReadOnlyDictionary<string, string> GetFilters() => ChartType.All.Where(t => t != ChartType.Doughnut)
        .ToDictionary(t => t, t => t switch { ChartType.MixedLineAndColumn => "Mixed — Line and Column", ChartType.TimelineRangeBars => "Timeline range bars", ChartType.RangeArea => "Range area", _ => char.ToUpperInvariant(t[0]) + t[1..] });
    protected override ChartData GetData() => Type switch
    {
        ChartType.Gauge => ChartData.Make([], ChartDataset.Make("Capacity (%)", 72)),
        ChartType.Tree => Points([], "Organization", new { name = "Company", children = new object[] {
            new { name = "Engineering", children = new[] { new { name = "Platform" }, new { name = "Applications" } } },
            new { name = "Operations", children = new[] { new { name = "Support" }, new { name = "Finance" } } } } }),
        ChartType.Sankey => ChartData.Make([], ChartDataset.Make("Visits", new object?[] {
            new { name = "Search" }, new { name = "Direct" }, new { name = "Products" }, new { name = "Checkout" } }.AsEnumerable())
            .Set("links", new[] { new { source = "Search", target = "Products", value = 60 }, new { source = "Direct", target = "Products", value = 40 }, new { source = "Products", target = "Checkout", value = 75 } })),
        ChartType.Graph => ChartData.Make([], ChartDataset.Make("Services", new object?[] {
            new { name = "Web" }, new { name = "API" }, new { name = "Database" }, new { name = "Worker" } }.AsEnumerable())
            .Set("links", new[] { new { source = "Web", target = "API" }, new { source = "API", target = "Database" }, new { source = "API", target = "Worker" }, new { source = "Worker", target = "API" } })),
        ChartType.Boxplot => Points(["Team A", "Team B", "Team C"], "Distribution", new[] { 2, 4, 6, 8, 12 }, new[] { 3, 5, 7, 9, 14 }, new[] { 1, 3, 5, 7, 10 }),
        ChartType.Candlestick => Points(["Mon", "Tue", "Wed"], "Price (open, close, low, high)", new[] { 20, 24, 18, 26 }, new[] { 24, 22, 21, 27 }, new[] { 22, 28, 20, 30 }),
        ChartType.Scatter => Points([], "Observations", new[] { 2, 4 }, new[] { 4, 7 }, new[] { 6, 5 }),
        ChartType.Bubble => Points([], "Observations (x, y, radius)", new[] { 2, 4, 8 }, new[] { 4, 7, 16 }, new[] { 6, 5, 12 }),
        ChartType.Heatmap => Points(["Mon", "Tue", "Wed"], "Requests", new[] { 0, 0, 10 }, new[] { 1, 0, 20 }, new[] { 2, 0, 6 }, new[] { 0, 1, 18 }, new[] { 1, 1, 7 }, new[] { 2, 1, 25 }),
        ChartType.RangeArea => Points(["Mon", "Tue", "Wed", "Thu"], "Temperature interval", new[] { 0, -5, 2 }, new[] { 1, -2, 6 }, new[] { 2, 1, 8 }, new[] { 3, -1, 5 }),
        ChartType.TimelineRangeBars => Points(["Planning", "Development", "Testing"], "Hours from project start", new[] { 0, 0, 4 }, new[] { 1, 3, 12 }, new[] { 2, 10, 16 }),
        ChartType.Sunburst or ChartType.Treemap => Points([], "Storage (GB)",
            new { name = "Documents", children = new[] { new { name = "Reports", value = 24 }, new { name = "Notes", value = 12 } } },
            new { name = "Media", children = new[] { new { name = "Images", value = 40 }, new { name = "Video", value = 60 } } }),
        ChartType.Radialbar => ChartData.Make(["Team A", "Team B", "Team C"], ChartDataset.Make("Completion (%)", 72, 48, 91)),
        ChartType.Radar => ChartData.Make(["Speed", "Quality", "Reliability", "Support", "Coverage"], ChartDataset.Make("Team A", 70, 90, 80, 60, 75), ChartDataset.Make("Team B", 90, 75, 65, 85, 80)),
        ChartType.Funnel => ChartData.Make(["Visited", "Signed up", "Activated", "Subscribed"], ChartDataset.Make("People", 100, 65, 40, 25)),
        ChartType.MixedLineAndColumn => ChartData.Make(["Mon", "Tue", "Wed", "Thu", "Fri"], ChartDataset.Make("Actual orders", 12, 18, 15, 25, 21).Set("type", "bar"), ChartDataset.Make("Target orders", 15, 16, 18, 20, 22).Set("type", "line")),
        ChartType.Pie or ChartType.Donut or ChartType.PolarArea => ChartData.Make(["Desktop", "Mobile", "Tablet"], ChartDataset.Make("Visits", 54, 35, 11)),
        _ => ChartData.Make(["Mon", "Tue", "Wed", "Thu", "Fri"], ChartDataset.Make("Orders", 12, 18, 15, 25, 21), ChartDataset.Make("Returns", 2, 3, 1, 4, 2))
    };
    public override object? GetOptions() => Type == ChartType.Heatmap ? new { yAxis = new { data = new[] { "Morning", "Evening" } } } : null;
    static ChartData Points(string[] labels, string name, params object?[] values) => ChartData.Make(labels, ChartDataset.Make(name, values.AsEnumerable()));
}
