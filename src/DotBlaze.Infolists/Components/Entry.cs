using DotBlaze.Support;

namespace DotBlaze.Infolists.Components;
using Component = global::DotBlaze.Schemas.Component;
using SchemaGuard = global::DotBlaze.Schemas.Components.SchemaGuard;

/// <summary>The base of infolist entries: a label and a value read from the record (a property path such as "Author.Name").</summary>
public abstract class Entry : Component
{
    public Func<object?, string>? Formatter { get; protected set; }
    public Func<object, object?>? StateResolver { get; protected set; }
    public object? DefaultState { get; protected set; }
    public string? PlaceholderText { get; protected set; }
    public string? HelperTextValue { get; protected set; }
    public string? TooltipText { get; protected set; }
    public bool IsLabelHidden { get; protected set; }
    public bool IsInlineLabel { get; protected set; }
    public string? HintText { get; protected set; }
    public string? HintIconName { get; protected set; }
    public string? HintColorName { get; protected set; }
    public string? HintTooltipText { get; protected set; }
    public string? AlignmentName { get; protected set; }
    public Func<object, string?>? UrlResolver { get; protected set; }
    public bool OpensUrlInNewTab { get; protected set; }

    /// <summary>The raw value for the record: the state callback, or the property path in Name (then the Default when empty).</summary>
    public virtual object? State(object record)
    {
        var state = StateResolver is not null ? StateResolver(record) : Name.Length == 0 ? null : Read(record, Name);
        return state is null || state is string { Length: 0 } ? DefaultState ?? state : state;
    }
    /// <summary>Reads a property path from a model, or a key from a dictionary / JSON item (repeatable entries).</summary>
    public static object? Read(object record, string path) => record switch
    {
        JsonItem item => item[path],
        IReadOnlyDictionary<string, object?> map => map.GetValueOrDefault(path),
        IReadOnlyDictionary<string, string> map => map.GetValueOrDefault(path),
        _ => PropertyPath.Read(record, path)
    };
    /// <summary>The value as text, after FormatStateUsing.</summary>
    public virtual string Display(object record) => Format(State(record));
    public virtual string Format(object? value) => Formatter is not null ? Formatter(value) : PropertyPath.Format(value);
    /// <summary>The link of the entry for this record, if any.</summary>
    public string? Url(object record) => UrlResolver?.Invoke(record);

    /// <summary>Whether a state counts as empty (null, empty string or empty list): the placeholder is shown instead.</summary>
    public static bool IsEmpty(object? state) => state switch
    {
        null => true,
        string text => text.Length == 0,
        System.Collections.IEnumerable list => !list.GetEnumerator().MoveNext(),
        _ => false
    };
    /// <summary>A list state as its items; a scalar as a single item; null as none.</summary>
    public static IReadOnlyList<object?> Items(object? state) => state switch
    {
        null => [],
        string text => [text],
        System.Collections.IDictionary dictionary => [dictionary],
        System.Collections.IEnumerable list => list.Cast<object?>().ToArray(),
        _ => [state]
    };
}

/// <summary>Fluent options shared by all entries.</summary>
public abstract class Entry<TSelf> : Entry where TSelf : Entry<TSelf>
{
    protected Entry(string name)
    {
        Name = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name.Split('.')[^1], "(?<=[a-z])([A-Z])", " $1");
    }
    TSelf Self => (TSelf)this;
    public TSelf Label(string label) { LabelText = label; return Self; }
    public TSelf HiddenLabel(bool hidden = true) { IsLabelHidden = hidden; return Self; }
    /// <summary>The label on the left of the value instead of above it.</summary>
    public TSelf InlineLabel(bool inline = true) { IsInlineLabel = inline; return Self; }
    public TSelf FormatStateUsing(Func<object?, string> format) { Formatter = format; return Self; }
    /// <summary>Computes the entry's value from the record instead of reading the property named by Name.</summary>
    public TSelf State(Func<object, object?> resolve) { StateResolver = resolve; return Self; }
    /// <summary>The value used when the record's value is null or empty.</summary>
    public TSelf Default(object? state) { DefaultState = state; return Self; }
    /// <summary>Text shown (in gray) when the value is empty.</summary>
    public TSelf Placeholder(string text) { PlaceholderText = text; return Self; }
    public TSelf HelperText(string text) { HelperTextValue = text; return Self; }
    public TSelf Tooltip(string text) { TooltipText = text; return Self; }
    /// <summary>Text on the right of the label.</summary>
    public TSelf Hint(string hint) { HintText = hint; return Self; }
    public TSelf HintIcon(string icon, string? tooltip = null) { HintIconName = icon; HintTooltipText = tooltip; return Self; }
    public TSelf HintColor(string color) { HintColorName = SchemaGuard.Color(color); return Self; }
    /// <summary>start, center, end or justify.</summary>
    public TSelf Alignment(string alignment) { AlignmentName = SchemaGuard.OneOf(alignment, nameof(alignment), "start", "center", "end", "justify"); return Self; }
    public TSelf AlignCenter() => Alignment("center");
    public TSelf AlignEnd() => Alignment("end");
    /// <summary>Makes the value a link. Only http(s), mailto, tel and relative URLs are rendered.</summary>
    public TSelf Url(Func<object, string?> url, bool openInNewTab = false) { UrlResolver = url; OpensUrlInNewTab = openInNewTab; return Self; }
    public TSelf Url(string url, bool openInNewTab = false) => Url(_ => url, openInNewTab);
    public TSelf OpenUrlInNewTab(bool newTab = true) { OpensUrlInNewTab = newTab; return Self; }
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
}
