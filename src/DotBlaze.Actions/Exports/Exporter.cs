using DotBlaze.Support;

namespace DotBlaze.Actions.Exports;

public enum ExportFormat { Csv, Xlsx }
public sealed class ExportColumn
{
    public required string Name { get; init; }
    public string LabelText { get; private set; } = "";
    public Func<object?, string>? Formatter { get; private set; }
    public static ExportColumn Make(string name) => new() { Name = name, LabelText = name };
    public ExportColumn Label(string text) { LabelText = text; return this; }
    public ExportColumn FormatStateUsing(Func<object?, string> formatter) { Formatter = formatter; return this; }
    public string Value(object record) { var value = PropertyPath.Read(record, Name); return Formatter?.Invoke(value) ?? PropertyPath.Format(value); }
}

public abstract class Exporter<T> where T : Model<T>, new()
{
    public abstract IReadOnlyList<ExportColumn> GetColumns();
}
public sealed record ExportFile(byte[] Content, string Name, string ContentType);
