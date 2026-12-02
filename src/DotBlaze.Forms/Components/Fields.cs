namespace DotBlaze.Forms.Components;

public sealed class TextInput(string name) : Field<TextInput>(name)
{
    public static TextInput Make(string name) => new(name);
    public TextInput Numeric() { InputType = "number"; return this; }
    public TextInput Email() { InputType = "email"; return this; }
    public TextInput Password() { InputType = "password"; return this; }
    public TextInput MinValue(decimal value) { Minimum = value; return this; }
    public TextInput MaxValue(decimal value) { Maximum = value; return this; }
}

public sealed class Textarea : Field<Textarea>
{
    public int RowCount { get; private set; } = 5;
    Textarea(string name) : base(name) { InputType = "textarea"; }
    public static Textarea Make(string name) => new(name);
    public Textarea Rows(int rows) { ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1); RowCount = rows; return this; }
}

public sealed class Select : Field<Select>
{
    Select(string name) : base(name) { InputType = "select"; }
    public static Select Make(string name) => new(name);
    public Select Options(IReadOnlyDictionary<string, string> options) { Choices = new Dictionary<string, string>(options); return this; }
}

public sealed class Toggle : Field<Toggle>
{
    Toggle(string name) : base(name) { InputType = "checkbox"; DefaultValue = "false"; }
    public static Toggle Make(string name) => new(name);
}

public sealed class Checkbox : Field<Checkbox>
{
    Checkbox(string name) : base(name) { InputType = "checkbox"; DefaultValue = "false"; }
    public static Checkbox Make(string name) => new(name);
}

public sealed class DatePicker : Field<DatePicker>
{
    DatePicker(string name) : base(name) { InputType = "date"; }
    public static DatePicker Make(string name) => new(name);
}

public sealed class DateTimePicker : Field<DateTimePicker>
{
    DateTimePicker(string name) : base(name) { InputType = "datetime-local"; }
    public static DateTimePicker Make(string name) => new(name);
}
