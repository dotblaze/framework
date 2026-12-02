using DotBlaze.Schemas;
using DotBlaze.Support;

namespace DotBlaze.Infolists.Components;
using Component = global::DotBlaze.Schemas.Component;

public sealed class TextEntry : Component
{
    Func<object?, string>? formatter;
    public bool IsBadge { get; private set; }
    public static TextEntry Make(string name) => new() { Name = name, LabelText = name };
    public TextEntry Label(string label) { LabelText = label; return this; }
    public TextEntry Badge() { IsBadge = true; return this; }
    public TextEntry FormatStateUsing(Func<object?, string> format) { formatter = format; return this; }
    public string Display(object record)
    {
        var value = PropertyPath.Read(record, Name);
        return formatter is null ? PropertyPath.Format(value) : formatter(value);
    }
}
