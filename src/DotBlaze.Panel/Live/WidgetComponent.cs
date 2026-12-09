using DotBlaze.Widgets;

namespace DotBlaze.Panel.Live;

/// <summary>
/// Renders a widget that polls, loads lazily or has chart filters. Only widget types registered on the panel
/// (dashboard and page widgets) can be rendered, and CanView() is checked on every request.
/// </summary>
[LiveName("panel::widget")]
public sealed partial class WidgetComponent(PanelRuntime runtime) : LiveComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string? TenantKey { get; set; }
    [Locked] public string WidgetType { get; set; } = "";
    /// <summary>The selected chart filter.</summary>
    public string? Filter { get; set; }
    public Widget Widget { get; private set; } = null!;
    public override string View => "/Views/Panel/WidgetLive.blade.html";

    public override async Task Mount() { await runtime.Initialize(PanelId, TenantKey); await runtime.LiveWidget(PanelId, WidgetType); }
    public override Task Hydrate() => runtime.Initialize(PanelId, TenantKey);
    public override Task Updating(string property, object? value)
    {
        if (property != nameof(Filter) || value is not (null or string { Length: <= 100 })) throw new LiveException("Invalid widget state.");
        return Task.CompletedTask;
    }
    public override async Task Rendering()
    {
        Widget = await runtime.LiveWidget(PanelId, WidgetType);
        if (Widget is ChartWidget chart) chart.Filter = Filter;
        await Widget.Load();
        if (Widget is ChartWidget loaded) Filter = loaded.Filter;
    }
    public override string Placeholder() => "<div class=\"fi-wi-widget fi-wi-placeholder card\" aria-busy=\"true\"><div class=\"fi-wi-placeholder-bar\"></div><div class=\"fi-wi-placeholder-bar\"></div></div>";

    /// <summary>Reloads the widget (polling and the "panel-widgets-refresh" event).</summary>
    [On("panel-widgets-refresh")]
    public void Refresh() { }
}
