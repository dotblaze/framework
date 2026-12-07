using System.Reflection;

namespace DotBlaze.Schemas.Components;

/// <summary>
/// Grid columns per breakpoint, like Filament's <c>columns(['default' =&gt; 1, 'md' =&gt; 2, 'xl' =&gt; 3])</c>.
/// Breakpoints follow Tailwind: sm 640px, md 768px, lg 1024px, xl 1280px, 2xl 1536px.
/// </summary>
public sealed record GridColumns(int Default = 1, int? Sm = null, int? Md = null, int? Lg = null, int? Xl = null, int? Xxl = null)
{
    public static readonly string[] Breakpoints = ["sm", "md", "lg", "xl", "2xl"];
    /// <summary>The most columns at any breakpoint (column spans are capped to it).</summary>
    public int Max => new[] { Default, Sm ?? 0, Md ?? 0, Lg ?? 0, Xl ?? 0, Xxl ?? 0 }.Max();
    public bool IsResponsive => Sm is not null || Md is not null || Lg is not null || Xl is not null || Xxl is not null;
    public int? At(string breakpoint) => breakpoint switch { "sm" => Sm, "md" => Md, "lg" => Lg, "xl" => Xl, "2xl" => Xxl, _ => Default };

    /// <summary>Reads an int, a dictionary (default, sm, md, lg, xl, 2xl) or an anonymous object (default, sm, md, lg, xl, xxl).</summary>
    public static GridColumns From(object columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns is int count) return new(Check(count));
        if (columns is GridColumns grid) return grid;
        IEnumerable<KeyValuePair<string, object?>> pairs = columns switch
        {
            IReadOnlyDictionary<string, int> map => map.Select(p => new KeyValuePair<string, object?>(p.Key, p.Value)),
            IDictionary<string, int> map => map.Select(p => new KeyValuePair<string, object?>(p.Key, p.Value)),
            _ => columns.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => new KeyValuePair<string, object?>(p.Name, p.GetValue(columns)))
        };
        var result = new GridColumns(1);
        foreach (var (key, raw) in pairs)
        {
            if (raw is not int value) throw new ArgumentException($"Column count for '{key}' must be an int.", nameof(columns));
            Check(value);
            result = key.TrimStart('_').ToLowerInvariant() switch
            {
                "default" => result with { Default = value },
                "sm" => result with { Sm = value }, "md" => result with { Md = value }, "lg" => result with { Lg = value },
                "xl" => result with { Xl = value }, "2xl" or "xxl" => result with { Xxl = value },
                _ => throw new ArgumentException($"Unknown breakpoint '{key}'. Use default, sm, md, lg, xl or 2xl.", nameof(columns))
            };
        }
        return result;
    }
    static int Check(int value) { ArgumentOutOfRangeException.ThrowIfLessThan(value, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 12); return value; }
}

/// <summary>A component that holds other components (sections, grids, tabs, wizard steps ...). Layouts span the full row by default.</summary>
public abstract class LayoutComponent : Component
{
    private protected IReadOnlyList<Component> ChildComponents = [];
    public override IReadOnlyList<Component> Children => ChildComponents;
    public GridColumns GridColumns { get; private protected set; } = new(1);
    /// <summary>The largest column count of the layout's grid.</summary>
    public int ColumnCount => GridColumns.Max;
    public string? HeadingText => LabelText.Length == 0 ? null : LabelText;
    protected LayoutComponent() { ColumnSpanValue = 0; }

    /// <summary>A stable, HTML-safe identifier for client-side state (active tab, collapsed state, wizard step): the Key, or a slug of the label.</summary>
    public string Identifier(string prefix)
    {
        var source = KeyValue ?? (LabelText.Length > 0 ? LabelText : string.Join('-', Children.Select(c => c.LabelText.Length > 0 ? c.LabelText : c.Name)));
        var slug = new string(source.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        if (slug.Length > 48) slug = slug[..48].Trim('-');
        return prefix + "-" + (slug.Length == 0 ? "component" : slug);
    }
}

/// <summary>Fluent options shared by layout components.</summary>
public abstract class LayoutComponent<TSelf> : LayoutComponent where TSelf : LayoutComponent<TSelf>
{
    TSelf Self => (TSelf)this;
    /// <summary>The components inside the layout.</summary>
    public TSelf Schema(params Component[] components) { ChildComponents = components.ToArray(); return Self; }
    /// <summary>Alias of <see cref="Schema"/>.</summary>
    public TSelf Components(params Component[] components) => Schema(components);
    public TSelf Columns(int columns) { GridColumns = GridColumns.From(columns); return Self; }
    /// <summary>Responsive columns: <c>Columns(new { @default = 1, md = 2, xl = 3 })</c> or a dictionary.</summary>
    public TSelf Columns(object columns) { GridColumns = GridColumns.From(columns); return Self; }
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
}
