using DotBlaze.Support;

namespace DotBlaze.Infolists.Components;
using Component = global::DotBlaze.Schemas.Component;

/// <summary>The base of infolist entries: a label and a value read from the record (a property path such as "Author.Name").</summary>
public abstract class Entry : Component
{
    public Func<object?, string>? Formatter { get; protected set; }
    public Func<object, object?>? StateResolver { get; protected set; }
    public string? PlaceholderText { get; protected set; }
    public string? HelperTextValue { get; protected set; }
    public string? TooltipText { get; protected set; }
    public bool IsLabelHidden { get; protected set; }
    public bool IsInlineLabel { get; protected set; }

    /// <summary>The raw value for the record: the state callback, or the property path in Name.</summary>
    public virtual object? State(object record) => StateResolver is not null ? StateResolver(record) : Name.Length == 0 ? null : PropertyPath.Read(record, Name);
    /// <summary>The value as text, after FormatStateUsing.</summary>
    public virtual string Display(object record) => Format(State(record));
    public virtual string Format(object? value) => Formatter is not null ? Formatter(value) : PropertyPath.Format(value);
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
    public TSelf InlineLabel(bool inline = true) { IsInlineLabel = inline; return Self; }
    public TSelf FormatStateUsing(Func<object?, string> format) { Formatter = format; return Self; }
    /// <summary>Computes the entry's value from the record instead of reading the property named by Name.</summary>
    public TSelf State(Func<object, object?> resolve) { StateResolver = resolve; return Self; }
    public TSelf Placeholder(string text) { PlaceholderText = text; return Self; }
    public TSelf HelperText(string text) { HelperTextValue = text; return Self; }
    public TSelf Tooltip(string text) { TooltipText = text; return Self; }
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
}
