using DotBlaze.Support;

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
    public bool IsToggleable { get; internal set; }
    public bool IsToggledHiddenByDefault { get; internal set; }
    public bool IsHidden { get; internal set; }
    /// <summary>start, center or end.</summary>
    public string Alignment { get; internal set; } = "start";
    public string? WidthValue { get; internal set; }
    public bool IsLabelHidden { get; internal set; }
    public bool IsWrapped { get; internal set; }
    public string? TooltipText { get; internal set; }
    /// <summary>A view that renders the cell instead of the built-in one (custom columns). Its model is the panel's CellView.</summary>
    public string? ViewPath { get; internal set; }
    public Dictionary<string, object?> ViewDataValues { get; } = new(StringComparer.Ordinal);
    public string? ExtraClasses { get; internal set; }
    public Func<object?, string>? Formatter { get; internal set; }
    public Func<object, object?>? StateResolver { get; internal set; }
    public Func<object, string?>? UrlResolver { get; internal set; }
    public bool OpensUrlInNewTab { get; internal set; }
    public string? PlaceholderText { get; internal set; }
    /// <summary>The name the panel uses to find the column's built-in cell view.</summary>
    public virtual string ViewName => GetType().Name.Split('`')[0];

    /// <summary>The raw cell value for the record.</summary>
    public virtual object? State(object record) => StateResolver is not null ? StateResolver(record) : PropertyPath.Read(record, Name);
    /// <summary>The cell value as text (used by the default cell, search results, exports and summaries).</summary>
    public virtual string Display(object record) => Format(State(record));
    public virtual string Format(object? value) => Formatter is not null ? Formatter(value) : PropertyPath.Format(value);
    /// <summary>True when the column is a direct model property, so it can be sorted and searched in the database.</summary>
    public bool IsQueryable => StateResolver is null;
}

/// <summary>Fluent options shared by all columns; each returns the column's own type.</summary>
public static class ColumnExtensions
{
    public static T Label<T>(this T column, string label) where T : Column { column.LabelText = label; return column; }
    public static T Sortable<T>(this T column, bool enabled = true) where T : Column { column.IsSortable = enabled; return column; }
    public static T Searchable<T>(this T column, bool enabled = true) where T : Column { column.IsSearchable = enabled; return column; }
    /// <summary>Lets users show and hide the column from the column manager.</summary>
    public static T Toggleable<T>(this T column, bool isToggledHiddenByDefault = false) where T : Column { column.IsToggleable = true; column.IsToggledHiddenByDefault = isToggledHiddenByDefault; return column; }
    public static T Hidden<T>(this T column, bool hidden = true) where T : Column { column.IsHidden = hidden; return column; }
    public static T Alignment<T>(this T column, string alignment) where T : Column
    {
        if (alignment is not ("start" or "center" or "end" or "left" or "right")) throw new ArgumentException("Use start, center or end.", nameof(alignment));
        column.Alignment = alignment switch { "left" => "start", "right" => "end", _ => alignment }; return column;
    }
    public static T AlignCenter<T>(this T column) where T : Column => column.Alignment("center");
    public static T AlignEnd<T>(this T column) where T : Column => column.Alignment("end");
    public static T Width<T>(this T column, string width) where T : Column
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(width, @"^\d+(\.\d+)?(px|rem|em|%|ch)$")) throw new ArgumentException("Use a CSS length such as 12rem or 30%.", nameof(width));
        column.WidthValue = width; return column;
    }
    public static T HiddenLabel<T>(this T column, bool hidden = true) where T : Column { column.IsLabelHidden = hidden; return column; }
    public static T Wrap<T>(this T column, bool wrap = true) where T : Column { column.IsWrapped = wrap; return column; }
    public static T Tooltip<T>(this T column, string text) where T : Column { column.TooltipText = text; return column; }
    public static T FormatStateUsing<T>(this T column, Func<object?, string> format) where T : Column { column.Formatter = format; return column; }
    /// <summary>Computes the cell value from the record. Computed columns cannot be sorted or searched in the database.</summary>
    public static T State<T>(this T column, Func<object, object?> resolve) where T : Column { column.StateResolver = resolve; return column; }
    public static T Url<T>(this T column, Func<object, string?> url, bool openInNewTab = false) where T : Column { column.UrlResolver = url; column.OpensUrlInNewTab = openInNewTab; return column; }
    public static T Placeholder<T>(this T column, string text) where T : Column { column.PlaceholderText = text; return column; }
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
}
