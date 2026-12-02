using DotBlaze.Support;

namespace DotBlaze.Tables.Columns;

public sealed class TextColumn
{
    public string Name { get; }
    public string LabelText { get; private set; }
    public bool IsSortable { get; private set; }
    public bool IsSearchable { get; private set; }
    public bool IsBadge { get; private set; }
    public string? DateFormat { get; private set; }
    public Func<object?, string>? Formatter { get; private set; }
    TextColumn(string name) { Name = name; LabelText = name; }
    public static TextColumn Make(string name) => new(name);
    public TextColumn Label(string label) { LabelText = label; return this; }
    public TextColumn Sortable(bool enabled = true) { IsSortable = enabled; return this; }
    public TextColumn Searchable(bool enabled = true) { IsSearchable = enabled; return this; }
    public TextColumn Badge(bool enabled = true) { IsBadge = enabled; return this; }
    public TextColumn DateTime(string format = "yyyy-MM-dd HH:mm") { DateFormat = format; return this; }
    public TextColumn FormatStateUsing(Func<object?, string> format) { Formatter = format; return this; }
    public string Display(object record)
    {
        var value = PropertyPath.Read(record, Name);
        return Formatter is not null ? Formatter(value) : DateFormat is not null && value is IFormattable formatted
            ? formatted.ToString(DateFormat, System.Globalization.CultureInfo.InvariantCulture) : PropertyPath.Format(value);
    }
}
