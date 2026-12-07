namespace DotBlaze.Tables.Columns;

public sealed class TextColumn : Column
{
    TextColumn(string name) : base(name) { }
    public bool IsBadge { get; private set; }
    public string? DateFormat { get; private set; }
    public static TextColumn Make(string name) => new(name);
    public TextColumn Badge(bool enabled = true) { IsBadge = enabled; return this; }
    public TextColumn DateTime(string format = "yyyy-MM-dd HH:mm") { DateFormat = format; return this; }
    public TextColumn Date(string format = "yyyy-MM-dd") => DateTime(format);
    public override string Format(object? value) => Formatter is null && DateFormat is not null && value is IFormattable formatted
        ? formatted.ToString(DateFormat, System.Globalization.CultureInfo.InvariantCulture) : base.Format(value);
}
