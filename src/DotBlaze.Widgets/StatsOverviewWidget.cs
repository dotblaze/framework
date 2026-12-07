namespace DotBlaze.Widgets;

public abstract class StatsOverviewWidget : Widget
{
    public override string ColumnSpan => "full";
    public abstract Task<IReadOnlyList<Stat>> GetStats();
    /// <summary>The stats after Load(); filled by the panel before rendering.</summary>
    public IReadOnlyList<Stat> Stats { get; private set; } = [];
    public override async Task Load() => Stats = await GetStats();
    /// <summary>Stat cards per row from the lg breakpoint; null picks 3 or 4 from the number of stats, as Filament does.</summary>
    public virtual int? Columns => null;
    public int ResolvedColumns => Columns is int n and > 0 and <= 6 ? n : Stats.Count < 3 ? Math.Max(Stats.Count, 1) : Stats.Count % 3 != 1 ? 3 : 4;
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
    /// <summary>Extra HTML attributes for the stat card.</summary>
    public IReadOnlyDictionary<string, string> ExtraAttributeValues => extraAttributes;
    readonly Dictionary<string, string> extraAttributes = new(StringComparer.OrdinalIgnoreCase);
    public Stat ExtraAttributes(IReadOnlyDictionary<string, string> attributes)
    {
        foreach (var (name, value) in attributes)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_:][-a-zA-Z0-9_:.]*$") || name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use safe attribute names (event handlers are not allowed).", nameof(attributes));
            extraAttributes[name] = value;
        }
        return this;
    }
    public Stat Url(string url, bool openInNewTab = false) { UrlValue = url; OpensUrlInNewTab = openInNewTab; return this; }
}
