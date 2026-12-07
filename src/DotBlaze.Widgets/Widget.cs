namespace DotBlaze.Widgets;

/// <summary>
/// The base of dashboard and page widgets. Built-in widgets have panel views; a custom widget sets <see cref="View"/>
/// to its own Razor view, whose model is the widget instance (load extra data in <see cref="Load"/>).
/// </summary>
public abstract class Widget
{
    static readonly string[] Breakpoints = ["default", "sm", "md", "lg", "xl", "2xl"];

    /// <summary>Order on the dashboard (lower first); widgets with the same sort keep their registration order.</summary>
    public virtual int Sort => 0;
    /// <summary>
    /// Grid columns the widget spans (out of the page's widget columns): "1", "2" … or "full".
    /// Use <see cref="ColumnSpans"/> for a responsive span.
    /// </summary>
    public virtual string ColumnSpan => "1";
    /// <summary>
    /// A responsive column span by breakpoint, like Filament's <c>$columnSpan = ['md' =&gt; 2, 'xl' =&gt; 3]</c>:
    /// keys are default, sm, md, lg, xl and 2xl; values are a number or "full". Null uses <see cref="ColumnSpan"/>.
    /// </summary>
    public virtual IReadOnlyDictionary<string, string>? ColumnSpans => null;
    public virtual string? Heading => null;
    public virtual string? Description => null;
    /// <summary>A custom view for this widget; null uses the built-in view for its type.</summary>
    public virtual string? View => null;
    /// <summary>Reloads the widget every interval (for example "10s"), or never when null.</summary>
    public virtual string? PollingInterval => null;
    /// <summary>Renders a placeholder first and loads the widget when it scrolls into view.</summary>
    public virtual bool IsLazy => false;
    public virtual Task<bool> CanView() => Task.FromResult(true);
    /// <summary>Loads the widget's data before rendering.</summary>
    public virtual Task Load() => Task.CompletedTask;
    public virtual string ViewName => GetType().BaseType is { IsAbstract: true } parent && parent != typeof(Widget) ? parent.Name.Split('`')[0] : GetType().Name.Split('`')[0];

    /// <summary>The validated span per breakpoint: a number of columns or "full".</summary>
    public IReadOnlyDictionary<string, string> ResolvedColumnSpans()
    {
        // A single span applies from md, where the dashboard grid gets its columns (phones show one column).
        var spans = ColumnSpans ?? (ColumnSpan is "full" or "1" ? new Dictionary<string, string> { ["default"] = ColumnSpan } : new() { ["default"] = "1", ["md"] = ColumnSpan });
        var result = new Dictionary<string, string>();
        foreach (var (breakpoint, span) in spans)
        {
            if (!Breakpoints.Contains(breakpoint)) throw new ArgumentException($"Unknown breakpoint '{breakpoint}'. Use {string.Join(", ", Breakpoints)}.");
            if (span != "full" && !(int.TryParse(span, out var n) && n is > 0 and <= 12)) throw new ArgumentException("A column span is 1 to 12 or \"full\".");
            result[breakpoint] = span;
        }
        return result;
    }

    /// <summary>Whether a polling interval is a valid live:poll interval such as "10s" or "500ms".</summary>
    public static bool IsValidInterval(string? interval) => interval is not null && System.Text.RegularExpressions.Regex.IsMatch(interval, "^[1-9][0-9]{0,5}(ms|s)$");
}

/// <summary>
/// Columns of a widget grid by breakpoint (default, sm, md, lg, xl, 2xl). An int means one column on phones and that
/// many from the md breakpoint, as Filament's dashboard does.
/// </summary>
public sealed record WidgetColumns(IReadOnlyDictionary<string, int> Values)
{
    public static implicit operator WidgetColumns(int columns) => new(new Dictionary<string, int> { ["default"] = 1, ["md"] = columns });
    public static WidgetColumns Responsive(IReadOnlyDictionary<string, int> columns) => new(columns);
    /// <summary>The CSS custom properties of the grid (--fi-cols-{breakpoint}).</summary>
    public string GridStyle() => string.Concat(Values.Where(v => v.Value is > 0 and <= 12).Select(v => $"--fi-cols-{v.Key}:{v.Value};"));
}
