namespace DotBlaze.Widgets;

public abstract class StatsOverviewWidget : Widget
{
    public override string ColumnSpan => "full";
    public abstract Task<IReadOnlyList<Stat>> GetStats();
    /// <summary>The stats after Load(); filled by the panel before rendering.</summary>
    public IReadOnlyList<Stat> Stats { get; private set; } = [];
    public override async Task Load() => Stats = await GetStats();
}

public sealed class Stat
{
    public required string Label { get; init; }
    public required string Value { get; init; }
    public string? DescriptionText { get; private set; }
    public string? DescriptionIconName { get; private set; }
    public string DescriptionIconPosition { get; private set; } = "after";
    public string? ColorName { get; private set; }
    public string? IconName { get; private set; }
    public IReadOnlyList<double> ChartValues { get; private set; } = [];
    public string? UrlValue { get; private set; }
    public bool OpensUrlInNewTab { get; private set; }
    public static Stat Make(string label, object value) => new() { Label = label, Value = Support.PropertyPath.Format(value) };
    public Stat Description(string description) { DescriptionText = description; return this; }
    /// <summary>An icon next to the description, such as heroicon-m-arrow-trending-up; position is "before" or "after".</summary>
    public Stat DescriptionIcon(string icon, string position = "after")
    {
        if (position is not ("before" or "after")) throw new ArgumentException("Use before or after.", nameof(position));
        DescriptionIconName = icon; DescriptionIconPosition = position; return this;
    }
    /// <summary>A panel color name (success, danger, warning, info, primary, gray or a custom one) for the description and chart.</summary>
    public Stat Color(string color) { ColorName = color; return this; }
    public Stat Icon(string icon) { IconName = icon; return this; }
    /// <summary>A small sparkline drawn under the value.</summary>
    public Stat Chart(params double[] values) { ChartValues = values; return this; }
    public Stat Url(string url, bool openInNewTab = false) { UrlValue = url; OpensUrlInNewTab = openInNewTab; return this; }
}
