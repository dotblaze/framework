namespace DotBlaze.Tables.Filters;

/// <summary>
/// The base of table filters. A filter's state is a set of string values in the table's filter state, keyed by
/// <see cref="StateKeys"/> (the filter name for single-value filters, "name.field" for filters with a form).
/// </summary>
public abstract class BaseFilter
{
    protected BaseFilter(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_.]*$")) throw new ArgumentException("Use a property-style filter name.", nameof(name));
        Name = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name.Split('.')[^1], "(?<=[a-z])([A-Z])", " $1");
    }
    public string Name { get; }
    public string LabelText { get; internal set; }
    /// <summary>A view that renders the filter's controls instead of the built-in one (custom filters). Its model is the panel's FilterView.</summary>
    public string? ViewPath { get; internal set; }
    public int? ColumnSpanValue { get; internal set; }
    /// <summary>The filter-state keys this filter owns.</summary>
    public virtual IReadOnlyList<string> StateKeys => [Name];
    /// <summary>Default state applied when the table first loads.</summary>
    public virtual IReadOnlyDictionary<string, string> DefaultState => StateKeys.ToDictionary(k => k, k => k == Name ? DefaultValue ?? "" : "");
    public virtual string ViewName => GetType().Name.Split('`')[0];
    /// <summary>An error message when submitted state is invalid (for example, an unknown option), otherwise null.</summary>
    public virtual string? Validate(IReadOnlyDictionary<string, string> state) => null;
    /// <summary>True when any of the filter's state values is set.</summary>
    public virtual bool IsActive(IReadOnlyDictionary<string, string> state) => StateKeys.Any(k => state.GetValueOrDefault(k, "").Length > 0);
    /// <summary>The active-filter indicator labels shown above the table ("Status: Published").</summary>
    public virtual IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) =>
        IsActive(state) ? [LabelText + ": " + string.Join(", ", StateKeys.Select(k => state.GetValueOrDefault(k, "")).Where(v => v.Length > 0))] : [];
    /// <summary>Constrains the query for the filter's current state. Only called when the filter is active.</summary>
    public abstract Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state) where T : Model<T>, new();
    /// <summary>Filters in-memory records (tables with custom data). By default the records are returned unchanged.</summary>
    public virtual IEnumerable<T> Apply<T>(IEnumerable<T> records, IReadOnlyDictionary<string, string> state) => records;
    /// <summary>Hidden filters are applied but not shown in the filter form.</summary>
    public bool IsHidden { get; internal set; }
    /// <summary>The state value a single-value filter starts with.</summary>
    public string? DefaultValue { get; internal set; }
    /// <summary>A custom query, a Func&lt;Query&lt;TModel&gt;, ..., Query&lt;TModel&gt;&gt; set with Query(...).</summary>
    public Delegate? QueryCallback { get; internal set; }
    protected Query<T> Invoke<T>(Query<T> query, params object?[] arguments) where T : Model<T>, new() =>
        QueryCallback is null ? query : QueryCallback.Method.GetParameters()[0].ParameterType == typeof(Query<T>)
            ? (Query<T>)QueryCallback.DynamicInvoke([query, .. arguments])!
            : throw new InvalidOperationException($"The query of filter '{Name}' is not for {typeof(T).Name}.");
}

public static class FilterExtensions
{
    public static T Label<T>(this T filter, string label) where T : BaseFilter { filter.LabelText = label; return filter; }
    public static T View<T>(this T filter, string view) where T : BaseFilter { ArgumentException.ThrowIfNullOrWhiteSpace(view); filter.ViewPath = view; return filter; }
    public static T ColumnSpan<T>(this T filter, int span) where T : BaseFilter { ArgumentOutOfRangeException.ThrowIfLessThan(span, 1); filter.ColumnSpanValue = span; return filter; }
    public static T ColumnSpanFull<T>(this T filter) where T : BaseFilter { filter.ColumnSpanValue = 12; return filter; }
    public static T Hidden<T>(this T filter, bool hidden = true) where T : BaseFilter { filter.IsHidden = hidden; return filter; }
    /// <summary>The value the filter starts with ("true"/"false" for ternary filters, an option key for select filters).</summary>
    public static T Default<T>(this T filter, string value = "true") where T : BaseFilter { filter.DefaultValue = value; return filter; }
}
