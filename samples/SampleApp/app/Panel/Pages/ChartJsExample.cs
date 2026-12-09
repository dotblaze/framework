using DotBlaze.Panel.Pages;

namespace SampleApp.Panel.Pages;

public sealed class ChartJsExample : Page
{
    public override string Title => "Custom Chart.js";
    public override string Slug => "chartjs-example";
    public override string? Subheading => "Use your own chart library on a custom panel page";
    public override string? NavigationIcon => "heroicon-o-chart-bar";
    public override string? NavigationGroup => "Insights";
    public override int NavigationSort => 2;
    public override string? View => "panel.chartjs-example";
}
