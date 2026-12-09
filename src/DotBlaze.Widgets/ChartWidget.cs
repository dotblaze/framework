using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotBlaze.Widgets;

/// <summary>
/// An ECharts chart in a widget card, like Filament's ChartWidget. Override <see cref="Type"/> and
/// <see cref="GetData"/> (or <see cref="GetDataAsync"/> to query the database):
/// <code>
/// public sealed class PostsChart : ChartWidget
/// {
///     public override string? Heading => "Posts per month";
///     public override string Type => ChartType.Line;
///     protected override ChartData GetData() => ChartData.Make(["Jan", "Feb", "Mar"], ChartDataset.Make("Posts", 4, 9, 7));
/// }
/// </code>
/// With <see cref="GetFilters"/> the card shows a select; the chosen key is in <see cref="Filter"/> when the data loads.
/// </summary>
public abstract class ChartWidget : Widget
{
    /// <summary>A supported chart family (see <see cref="ChartType"/>).</summary>
    public abstract string Type { get; }
    /// <summary>The panel color used for datasets without their own colors.</summary>
    public virtual string Color => "primary";
    /// <summary>The chart's maximum height, such as "300px".</summary>
    public virtual string? MaxHeight => null;
    /// <summary>Filter options (key → label) shown in a select in the card header; null for none.</summary>
    public virtual IReadOnlyDictionary<string, string>? GetFilters() => null;
    /// <summary>The filter selected at first; defaults to the first filter.</summary>
    public virtual string? DefaultFilter => GetFilters()?.Keys.FirstOrDefault();
    /// <summary>The selected filter key (validated against <see cref="GetFilters"/>).</summary>
    public string? Filter { get; set; }
    /// <summary>The ECharts options object (plain data, serialized to JSON), or null for the panel's defaults.</summary>
    public virtual object? GetOptions() => null;
    protected virtual ChartData GetData() => throw new NotImplementedException($"{GetType().Name} must override GetData() or GetDataAsync().");
    protected virtual Task<ChartData> GetDataAsync() => Task.FromResult(GetData());
    /// <summary>The data after <see cref="Load"/>.</summary>
    public ChartData Data { get; private set; } = new([], []);
    public override string ColumnSpan => "1";

    public override async Task Load()
    {
        var filters = GetFilters();
        if (Filter is null || filters is null || !filters.ContainsKey(Filter)) Filter = filters is null ? null : DefaultFilter;
        if (!ChartType.All.Contains(Type)) throw new InvalidOperationException($"Unknown chart type '{Type}'. Use one of {string.Join(", ", ChartType.All)}.");
        Data = await GetDataAsync();
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The ECharts configuration read by the panel script (panel color names are resolved in the browser).</summary>
    public string ConfigJson() => JsonSerializer.Serialize(new
    {
        renderer = "echarts",
        type = Type,
        color = Color,
        data = new
        {
            labels = Data.Labels,
            datasets = Data.Datasets.Select(d =>
            {
                var values = new Dictionary<string, object?>(d.Extra) { ["label"] = d.Label, ["data"] = d.Data };
                if (d.ColorName is not null) values["fiColor"] = d.ColorName;
                return values;
            }),
        },
        options = GetOptions(),
    }, Json);
}

/// <summary>The chart types of <see cref="ChartWidget.Type"/>.</summary>
public static class ChartType
{
    public const string Line = "line", Bar = "bar", Pie = "pie", Doughnut = "doughnut", PolarArea = "polarArea", Radar = "radar", Scatter = "scatter", Bubble = "bubble";
    public const string Area = "area", Column = "column", Boxplot = "boxplot", Candlestick = "candlestick", Donut = "donut",
        Heatmap = "heatmap", MixedLineAndColumn = "mixedLineAndColumn", Radialbar = "radialbar", RangeArea = "rangeArea",
        Sunburst = "sunburst", TimelineRangeBars = "timelineRangeBars", Treemap = "treemap", Funnel = "funnel",
        Gauge = "gauge", Sankey = "sankey", Tree = "tree", Graph = "graph";
    public static readonly IReadOnlyList<string> All = [Area, Bar, Boxplot, Bubble, Candlestick, Column, Donut, Heatmap, Line,
        MixedLineAndColumn, Pie, PolarArea, Radar, Radialbar, RangeArea, Scatter, Sunburst, TimelineRangeBars, Treemap, Funnel, Gauge, Sankey, Tree, Graph, Doughnut];
}

/// <summary>The labels and datasets of a chart (ECharts <c>data</c>).</summary>
public sealed record ChartData(IReadOnlyList<string> Labels, IReadOnlyList<ChartDataset> Datasets)
{
    public static ChartData Make(IEnumerable<string> labels, params ChartDataset[] datasets) => new(labels.ToArray(), datasets);
}

/// <summary>
/// One dataset. Data points are numbers, or objects for scatter ({ x, y }) and bubble ({ x, y, r }) charts.
/// Without colors it takes the widget's color; <see cref="Color"/> picks another panel color, and <see cref="Set"/>
/// passes any ECharts dataset option (itemStyle, lineStyle, areaStyle, smooth …).
/// </summary>
public sealed class ChartDataset
{
    public required string Label { get; init; }
    public required IReadOnlyList<object?> Data { get; init; }
    public string? ColorName { get; private set; }
    public Dictionary<string, object?> Extra { get; } = new(StringComparer.Ordinal);
    public static ChartDataset Make(string label, params double[] data) => new() { Label = label, Data = data.Cast<object?>().ToArray() };
    public static ChartDataset Make(string label, IEnumerable<object?> data) => new() { Label = label, Data = data.ToArray() };
    /// <summary>A panel color name (primary, success, danger, warning, info, gray or a custom one).</summary>
    public ChartDataset Color(string color) { ColorName = color; return this; }
    /// <summary>Sets a ECharts dataset option, such as Set("smooth", true) or Set("stack", "total").</summary>
    public ChartDataset Set(string option, object? value)
    {
        if (option is "label" or "data") throw new ArgumentException("Use Label and Data.", nameof(option));
        Extra[option] = value; return this;
    }
}
