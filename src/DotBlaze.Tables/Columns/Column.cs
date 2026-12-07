using DotBlaze.Support;
using DotBlaze.Tables.Columns.Summarizers;

namespace DotBlaze.Tables.Columns;

/// <summary>The base of table columns. The value is read from the record by property path (Name), or by a State callback.</summary>
public abstract class Column
{
    protected Column(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name.Split('.')[^1], "(?<=[a-z])([A-Z])", " $1");
    }
    public string Name { get; }
    public string LabelText { get; internal set; }
    public bool IsSortable { get; internal set; }
    public bool IsSearchable { get; internal set; }
    /// <summary>Searched by the table's search box (true unless the column is only searched individually).</summary>
    public bool IsGloballySearchable { get; internal set; } = true;
    /// <summary>Gets its own search input under the column header.</summary>
    public bool IsIndividuallySearchable { get; internal set; }
    /// <summary>A custom sort, a Func&lt;Query&lt;TModel&gt;, bool, Query&lt;TModel&gt;&gt; (the bool is "descending").</summary>
    public Delegate? SortQuery { get; internal set; }
    /// <summary>A custom search, a Func&lt;Query&lt;TModel&gt;, string, Query&lt;TModel&gt;&gt;.</summary>
    public Delegate? SearchQuery { get; internal set; }
    public bool IsToggleable { get; internal set; }
    public bool IsToggledHiddenByDefault { get; internal set; }
    public bool IsHidden { get; internal set; }
    /// <summary>start, center or end.</summary>
    public string Alignment { get; internal set; } = "start";
    public string? WidthValue { get; internal set; }
    /// <summary>In a Split layout: whether the column takes the free space (null: the layout decides).</summary>
    public bool? Grows { get; internal set; }
    public bool IsLabelHidden { get; internal set; }
    public bool IsWrapped { get; internal set; }
    public string? TooltipText { get; internal set; }
    public Func<object, string?>? TooltipResolver { get; internal set; }
    /// <summary>A view that renders the cell instead of the built-in one (custom columns). Its model is the panel's CellView.</summary>
    public string? ViewPath { get; internal set; }
    public Dictionary<string, object?> ViewDataValues { get; } = new(StringComparer.Ordinal);
    public string? ExtraClasses { get; internal set; }
    public Dictionary<string, string> ExtraAttributeValues { get; } = new(StringComparer.Ordinal);
    public Func<object?, string>? Formatter { get; internal set; }
    public Func<object, object?>? StateResolver { get; internal set; }
    public Func<object, string?>? UrlResolver { get; internal set; }
    public bool OpensUrlInNewTab { get; internal set; }
    public string? PlaceholderText { get; internal set; }
    public List<Summarizer> Summarizers { get; } = [];
    /// <summary>The name the panel uses to find the column's built-in cell view.</summary>
    public virtual string ViewName => GetType().Name.Split('`')[0];

    /// <summary>The raw cell value for the record.</summary>
    public virtual object? State(object record) => StateResolver is not null ? StateResolver(record) : PropertyPath.Read(record, Name);
    /// <summary>The cell value as text (used by the default cell, search results, exports and summaries).</summary>
    public virtual string Display(object record) => Format(State(record));
    public virtual string Format(object? value) => Formatter is not null ? Formatter(value) : PropertyPath.Format(value);
    /// <summary>True when the column is a direct model property, so it can be sorted and searched in the database.</summary>
    public bool IsQueryable => StateResolver is null;
    /// <summary>True when the table can sort by the column (a model property or a custom sort query).</summary>
    public bool CanSort => IsSortable && (IsQueryable || SortQuery is not null);
    /// <summary>The tooltip of a cell.</summary>
    public string? Tooltip(object record) => TooltipResolver?.Invoke(record) ?? TooltipText;
    /// <summary>Whether the column is editable inline (select, toggle, text input, checkbox columns).</summary>
    public virtual bool IsEditable => false;
}

/// <summary>Fluent options shared by all columns; each returns the column's own type.</summary>
public static class ColumnExtensions
{
    public static T Label<T>(this T column, string label) where T : Column { column.LabelText = label; return column; }
    public static T Sortable<T>(this T column, bool enabled = true) where T : Column { column.IsSortable = enabled; return column; }
    /// <summary>Sorts with a custom query, for computed or related columns: <c>.Sortable((Query&lt;Post&gt; q, bool desc) =&gt; ...)</c>.</summary>
    public static TColumn Sortable<TColumn, TModel>(this TColumn column, Func<Query<TModel>, bool, Query<TModel>> query) where TColumn : Column where TModel : Model<TModel>, new()
    { column.IsSortable = true; column.SortQuery = query; return column; }
    /// <summary>Makes the column searchable by the table search box, and with isIndividual, by its own input as well.</summary>
    public static T Searchable<T>(this T column, bool enabled = true, bool isIndividual = false, bool isGlobal = true) where T : Column
    { column.IsSearchable = enabled; column.IsIndividuallySearchable = enabled && isIndividual; column.IsGloballySearchable = isGlobal; return column; }
    /// <summary>Searches with a custom query: <c>.Searchable((Query&lt;Post&gt; q, string term) =&gt; q.Where(...))</c>.</summary>
    public static TColumn Searchable<TColumn, TModel>(this TColumn column, Func<Query<TModel>, string, Query<TModel>> query, bool isIndividual = false, bool isGlobal = true)
        where TColumn : Column where TModel : Model<TModel>, new()
    { column.Searchable(true, isIndividual, isGlobal); column.SearchQuery = query; return column; }
    /// <summary>Lets users show and hide the column from the column manager.</summary>
    public static T Toggleable<T>(this T column, bool isToggledHiddenByDefault = false) where T : Column { column.IsToggleable = true; column.IsToggledHiddenByDefault = isToggledHiddenByDefault; return column; }
    public static T Hidden<T>(this T column, bool hidden = true) where T : Column { column.IsHidden = hidden; return column; }
    public static T Visible<T>(this T column, bool visible = true) where T : Column { column.IsHidden = !visible; return column; }
    public static T Alignment<T>(this T column, string alignment) where T : Column
    {
        if (alignment is not ("start" or "center" or "end" or "left" or "right")) throw new ArgumentException("Use start, center or end.", nameof(alignment));
        column.Alignment = alignment switch { "left" => "start", "right" => "end", _ => alignment }; return column;
    }
    public static T AlignStart<T>(this T column) where T : Column => column.Alignment("start");
    public static T AlignCenter<T>(this T column) where T : Column => column.Alignment("center");
    public static T AlignEnd<T>(this T column) where T : Column => column.Alignment("end");
    public static T Width<T>(this T column, string width) where T : Column
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(width, @"^\d+(\.\d+)?(px|rem|em|%|ch)$")) throw new ArgumentException("Use a CSS length such as 12rem or 30%.", nameof(width));
        column.WidthValue = width; return column;
    }
    public static T Grow<T>(this T column, bool grow = true) where T : Column { column.Grows = grow; return column; }
    public static T HiddenLabel<T>(this T column, bool hidden = true) where T : Column { column.IsLabelHidden = hidden; return column; }
    public static T Wrap<T>(this T column, bool wrap = true) where T : Column { column.IsWrapped = wrap; return column; }
    public static T Tooltip<T>(this T column, string text) where T : Column { column.TooltipText = text; return column; }
    /// <summary>A tooltip computed from the record.</summary>
    public static T Tooltip<T>(this T column, Func<object, string?> text) where T : Column { column.TooltipResolver = text; return column; }
    public static T FormatStateUsing<T>(this T column, Func<object?, string> format) where T : Column { column.Formatter = format; return column; }
    /// <summary>Computes the cell value from the record. Computed columns cannot be sorted or searched in the database.</summary>
    public static T State<T>(this T column, Func<object, object?> resolve) where T : Column { column.StateResolver = resolve; return column; }
    /// <summary>Alias of State, as in Filament's getStateUsing().</summary>
    public static T GetStateUsing<T>(this T column, Func<object, object?> resolve) where T : Column => ColumnExtensions.State(column, resolve);
    public static T Url<T>(this T column, Func<object, string?> url, bool openInNewTab = false) where T : Column { column.UrlResolver = url; column.OpensUrlInNewTab = openInNewTab; return column; }
    public static T OpenUrlInNewTab<T>(this T column, bool enabled = true) where T : Column { column.OpensUrlInNewTab = enabled; return column; }
    public static T Placeholder<T>(this T column, string text) where T : Column { column.PlaceholderText = text; return column; }
    /// <summary>Adds summaries (Sum, Average, Count, Range) shown under the column for the page and all records.</summary>
    public static T Summarize<T>(this T column, params Summarizer[] summarizers) where T : Column { column.Summarizers.AddRange(summarizers); return column; }
    public static T View<T>(this T column, string view, IReadOnlyDictionary<string, object?>? data = null) where T : Column
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        column.ViewPath = view;
        foreach (var (key, value) in data ?? new Dictionary<string, object?>()) column.ViewDataValues[key] = value;
        return column;
    }
    public static T ExtraClasses<T>(this T column, string classes) where T : Column
    {
        if (classes.IndexOfAny(['"', '<', '>']) >= 0) throw new ArgumentException("Use plain class names.", nameof(classes));
        column.ExtraClasses = classes; return column;
    }
    /// <summary>HTML attributes added to the cell (values are encoded; names must be plain attribute names).</summary>
    public static T ExtraAttributes<T>(this T column, IReadOnlyDictionary<string, string> attributes) where T : Column
    {
        foreach (var (name, value) in attributes)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_:][a-zA-Z0-9_.:-]*$") || name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Invalid attribute name '{name}'.", nameof(attributes));
            column.ExtraAttributeValues[name] = value;
        }
        return column;
    }
}
