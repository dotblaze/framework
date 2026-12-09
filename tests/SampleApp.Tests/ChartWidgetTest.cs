using System.Text.Json;
using DotBlaze.Widgets;
using SampleApp.Panel.Pages;

namespace SampleApp.Tests;

public class ChartWidgetTest
{
    [Fact]
    public async Task Every_catalog_family_serializes_with_explicit_renderer_and_data_table_values()
    {
        var catalog = new ChartCatalog();
        Assert.Equal(20, catalog.GetFilters().Count);
        foreach (var type in catalog.GetFilters().Keys)
        {
            catalog.Filter = type; await catalog.Load();
            var config = JsonDocument.Parse(catalog.ConfigJson()).RootElement;
            Assert.Equal("echarts", config.GetProperty("renderer").GetString());
            Assert.Equal(type, config.GetProperty("type").GetString());
            Assert.NotEmpty(catalog.Data.Datasets);
            Assert.All(catalog.Data.Datasets, dataset => Assert.NotEmpty(dataset.Data));
        }
        catalog.Filter = "invalid"; await catalog.Load();
        Assert.Equal(ChartType.Area, catalog.Filter);
        Assert.Contains(ChartType.Doughnut, ChartType.All);
    }

    [Fact]
    public async Task Unknown_types_fail_and_labels_are_json_escaped()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Probe("unknown").Load());
        var widget = new Probe(ChartType.Line); await widget.Load();
        Assert.DoesNotContain("<script>", widget.ConfigJson());
        Assert.Throws<ArgumentException>(() => ChartDataset.Make("A", 1).Set("data", new[] {2}));
    }
    sealed class Probe(string type) : ChartWidget
    {
        public override string Type => type;
        protected override ChartData GetData() => ChartData.Make(["<script>alert(1)</script>"], ChartDataset.Make("<script>", 1));
    }
}
