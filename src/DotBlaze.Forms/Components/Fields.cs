using System.Globalization;
using System.Text.RegularExpressions;
using Rx = System.Text.RegularExpressions.Regex;

namespace DotBlaze.Forms.Components;

/// <summary>A single-line input: text, email, password, tel, url or number, with affixes, mask and datalist.</summary>
public sealed class TextInput(string name) : Field<TextInput>(name)
{
    public static TextInput Make(string name) => new(name);
    public bool IsRevealable { get; private set; }
    public string? MaskPattern { get; private set; }
    public string? AutocompleteValue { get; private set; }
    public IReadOnlyList<string> DatalistOptions { get; private set; } = [];
    public string? InputModeValue { get; private set; }
    public new TextInput Email() { InputType = "email"; return base.Email(); }
    public TextInput Password() { InputType = "password"; AutocompleteValue ??= "new-password"; return this; }
    /// <summary>Adds a button that shows and hides the password.</summary>
    public TextInput Revealable(bool revealable = true) { IsRevealable = revealable; return this; }
    public TextInput Tel() { InputType = "tel"; AddRule(new("tel", c => Rx.IsMatch(c.Value, @"^[+]?[0-9 ()./-]{3,30}$") ? null : c.Fail("tel", "Enter a valid phone number."))); return this; }
    public new TextInput Url() { InputType = "url"; return base.Url(); }
    public new TextInput Numeric() { InputType = "number"; StepValue ??= "any"; return base.Numeric(); }
    public new TextInput Integer() { InputType = "number"; StepValue = "1"; return base.Integer(); }
    public TextInput Step(decimal step) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step); StepValue = step.ToString(CultureInfo.InvariantCulture); return this; }
    /// <summary>A client-side input mask: 9 is a digit, a a letter, * any character; other characters are literal ("(999) 999-9999").</summary>
    public TextInput Mask(string pattern) { ArgumentException.ThrowIfNullOrEmpty(pattern); MaskPattern = pattern; return this; }
    /// <summary>The autocomplete attribute; false turns browser autocomplete off.</summary>
    public TextInput Autocomplete(string value) { AutocompleteValue = value; return this; }
    public TextInput Autocomplete(bool enabled) { AutocompleteValue = enabled ? "on" : "off"; return this; }
    public TextInput Datalist(params string[] options) { DatalistOptions = options; return this; }
    public TextInput InputMode(string mode) { InputModeValue = mode; return this; }
    /// <summary>Sets the native input type directly (search, week, month...).</summary>
    public TextInput Type(string type) { if (!Rx.IsMatch(type, "^[a-z-]+$")) throw new ArgumentException("Invalid input type."); InputType = type; return this; }
}

public sealed class Textarea : Field<Textarea>
{
    public int RowCount { get; private set; } = 5;
    public int? ColumnCount { get; private set; }
    public bool IsAutosize { get; private set; }
    Textarea(string name) : base(name) { InputType = "textarea"; }
    public static Textarea Make(string name) => new(name);
    public Textarea Rows(int rows) { ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1); RowCount = rows; return this; }
    public Textarea Cols(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ColumnCount = columns; return this; }
    /// <summary>Grows the textarea with its content.</summary>
    public Textarea Autosize(bool autosize = true) { IsAutosize = autosize; return this; }
}

/// <summary>A hidden input: kept in the form state and saved, never shown.</summary>
public sealed class Hidden : Field<Hidden>
{
    Hidden(string name) : base(name) { InputType = "hidden"; }
    public static Hidden Make(string name) => new(name);
}

/// <summary>A checkbox. Required means it must be checked (accepted).</summary>
public sealed class Checkbox : Field<Checkbox>
{
    Checkbox(string name) : base(name) { InputType = "checkbox"; DefaultValue = "false"; }
    public static Checkbox Make(string name) => new(name);
    public bool IsInline { get; private set; } = true;
    /// <summary>False puts the label above the checkbox, like other fields.</summary>
    public Checkbox Inline(bool inline = true) { IsInline = inline; return this; }
    public Checkbox Accepted() => Required();
    protected override string DefaultState(object? value) => value is true or "true" or "1" ? "true" : "false";
}

/// <summary>An on/off switch with optional colors and icons for each state.</summary>
public sealed class Toggle : Field<Toggle>
{
    Toggle(string name) : base(name) { InputType = "checkbox"; DefaultValue = "false"; }
    public static Toggle Make(string name) => new(name);
    public string OnColorName { get; private set; } = "primary";
    public string OffColorName { get; private set; } = "gray";
    public string? OnIconName { get; private set; }
    public string? OffIconName { get; private set; }
    public bool IsInline { get; private set; } = true;
    public Toggle OnColor(string color) { OnColorName = CheckName(color); return this; }
    public Toggle OffColor(string color) { OffColorName = CheckName(color); return this; }
    public Toggle OnIcon(string icon) { OnIconName = icon; return this; }
    public Toggle OffIcon(string icon) { OffIconName = icon; return this; }
    public Toggle Inline(bool inline = true) { IsInline = inline; return this; }
    public Toggle Accepted() => Required();
    protected override string DefaultState(object? value) => value is true or "true" or "1" ? "true" : "false";
}

/// <summary>A field with options: Select, Radio, CheckboxList, ToggleButtons.</summary>
public abstract class OptionsField<TSelf> : Field<TSelf> where TSelf : OptionsField<TSelf>
{
    protected OptionsField(string name) : base(name) { }
    public bool IsMultiple { get; protected set; }
    public int? MinimumItems { get; protected set; }
    public int? MaximumItems { get; protected set; }
    public IReadOnlyDictionary<string, string> OptionDescriptions { get; private set; } = new Dictionary<string, string>();
    /// <summary>Disabled options are shown but cannot be chosen.</summary>
    public Func<string, string, bool>? OptionDisabled { get; private set; }
    public TSelf Options(IReadOnlyDictionary<string, string> options) { Choices = new Dictionary<string, string>(options); OptionsResolver = null; return Self; }
    /// <summary>Options from a closure, evaluated for the current form state (dependent options).</summary>
    public TSelf Options(Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>> options) { OptionsResolver = options; return Self; }
    public TSelf Options(Func<IReadOnlyDictionary<string, string>> options) { OptionsResolver = _ => options(); return Self; }
    /// <summary>The enum's names as options, labelled "Some value" for SomeValue.</summary>
    public TSelf Options<TEnum>() where TEnum : struct, Enum =>
        Options(Enum.GetNames<TEnum>().ToDictionary(n => n, n => Rx.Replace(n, "(?<=[a-z])([A-Z])", " $1")));
    public TSelf Descriptions(IReadOnlyDictionary<string, string> descriptions) { OptionDescriptions = new Dictionary<string, string>(descriptions); return Self; }
    public TSelf DisableOptionWhen(Func<string, string, bool> disabled) { OptionDisabled = disabled; return Self; }
    public TSelf MinItems(int count) { ArgumentOutOfRangeException.ThrowIfNegative(count); MinimumItems = count; return Self; }
    public TSelf MaxItems(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); MaximumItems = count; return Self; }
    /// <summary>Yes/No options stored as true/false.</summary>
    public TSelf Boolean(string trueLabel = "Yes", string falseLabel = "No") => Options(new Dictionary<string, string> { ["true"] = trueLabel, ["false"] = falseLabel });

    public override Type ItemValueType => IsMultiple ? typeof(System.Text.Json.JsonElement) : base.ItemValueType;
    public List<string> SelectedValues(string value) => IsMultiple ? FieldState.ReadList(value) : string.IsNullOrEmpty(value) ? [] : [value];
    public override string ReadValue(object? value) => IsMultiple ? FieldState.FromList(value) : base.ReadValue(value);
    public override object? ConvertValue(string value, Type type) => IsMultiple ? FieldState.ToList(value, type) : base.ConvertValue(value, type);
    protected override string DefaultState(object? value) => IsMultiple ? FieldState.FromList(value) : base.DefaultState(value);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        List<string> values;
        try { values = SelectedValues(value); }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { return Message("array", "Choose from the available options."); }
        if (values.Count == 0) return IsRequired ? Message("required", $"{ValidationName} is required.") : null;
        var options = GetOptions(state);
        if (values.Any(v => !options.ContainsKey(v) || OptionDisabled?.Invoke(v, options[v]) == true)) return Message("in", "Choose an available option.");
        if (values.Distinct().Count() != values.Count) return Message("distinct", "Choose each option once.");
        if (MinimumItems is { } min && values.Count < min) return Message("min", $"Choose at least {min} options.");
        if (MaximumItems is { } max && values.Count > max) return Message("max", $"Choose at most {max} options.");
        return null;
    }
}

/// <summary>A select: native by default, or a searchable dropdown with Searchable() / Native(false); Multiple() stores a JSON array.</summary>
public sealed class Select : OptionsField<Select>
{
    Select(string name) : base(name) { InputType = "select"; }
    public static Select Make(string name) => new(name);
    public bool IsSearchable { get; private set; }
    public bool IsNative { get; private set; } = true;
    public bool IsPlaceholderSelectable { get; private set; } = true;
    public string? SearchPrompt { get; private set; }
    public string NoResultsMessage { get; private set; } = "No options match your search.";
    public Select Searchable(bool searchable = true) { IsSearchable = searchable; if (searchable) IsNative = false; return this; }
    public Select Native(bool native = true) { IsNative = native; return this; }
    public Select Multiple(bool multiple = true) { IsMultiple = multiple; DefaultValue = multiple ? "[]" : ""; if (multiple) IsNative = false; return this; }
    /// <summary>The placeholder option cannot be chosen again once a value is selected.</summary>
    public Select DisablePlaceholderSelection(bool disable = true) { IsPlaceholderSelectable = !disable; return this; }
    public Select SelectablePlaceholder(bool selectable = true) { IsPlaceholderSelectable = selectable; return this; }
    public Select SearchPromptText(string text) { SearchPrompt = text; return this; }
    public Select NoSearchResultsMessage(string text) { NoResultsMessage = text; return this; }
}

/// <summary>A list of checkboxes; the state is a JSON array of the checked option keys.</summary>
public sealed class CheckboxList : OptionsField<CheckboxList>
{
    CheckboxList(string name) : base(name) { InputType = "checkbox-list"; IsMultiple = true; DefaultValue = "[]"; }
    public static CheckboxList Make(string name) => new(name);
    public int ColumnCount { get; private set; } = 1;
    public bool IsSearchable { get; private set; }
    public bool IsBulkToggleable { get; private set; }
    public CheckboxList Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 6); ColumnCount = columns; return this; }
    public CheckboxList Searchable(bool searchable = true) { IsSearchable = searchable; return this; }
    /// <summary>Adds "Select all" / "Deselect all" links.</summary>
    public CheckboxList BulkToggleable(bool enabled = true) { IsBulkToggleable = enabled; return this; }
}

/// <summary>Radio buttons, stacked or inline, with optional descriptions.</summary>
public sealed class Radio : OptionsField<Radio>
{
    Radio(string name) : base(name) { InputType = "radio"; }
    public static Radio Make(string name) => new(name);
    public bool IsInline { get; private set; }
    public Radio Inline(bool inline = true) { IsInline = inline; return this; }
}

/// <summary>Options as a group of buttons (segmented control); Multiple() stores a JSON array.</summary>
public sealed class ToggleButtons : OptionsField<ToggleButtons>
{
    ToggleButtons(string name) : base(name) { InputType = "toggle-buttons"; }
    public static ToggleButtons Make(string name) => new(name);
    public IReadOnlyDictionary<string, string> OptionColors { get; private set; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> OptionIcons { get; private set; } = new Dictionary<string, string>();
    public bool IsInline { get; private set; }
    public bool IsGrouped { get; private set; }
    public int ColumnCount { get; private set; }
    public ToggleButtons Multiple(bool multiple = true) { IsMultiple = multiple; DefaultValue = multiple ? "[]" : ""; return this; }
    public ToggleButtons Colors(IReadOnlyDictionary<string, string> colors) { OptionColors = colors.ToDictionary(c => c.Key, c => CheckName(c.Value)); return this; }
    public ToggleButtons Icons(IReadOnlyDictionary<string, string> icons) { OptionIcons = new Dictionary<string, string>(icons); return this; }
    public ToggleButtons Inline(bool inline = true) { IsInline = inline; return this; }
    /// <summary>Joins the buttons into one segmented control.</summary>
    public ToggleButtons Grouped(bool grouped = true) { IsGrouped = grouped; return this; }
    public ToggleButtons Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ColumnCount = columns; return this; }
    public new ToggleButtons Boolean(string trueLabel = "Yes", string falseLabel = "No")
    {
        base.Boolean(trueLabel, falseLabel);
        OptionColors = new Dictionary<string, string> { ["true"] = "success", ["false"] = "danger" };
        OptionIcons = new Dictionary<string, string> { ["true"] = "o-check-circle", ["false"] = "o-x-circle" };
        return this;
    }
}

/// <summary>A color input with a swatch; the state is a hex, rgb(), rgba() or hsl() string.</summary>
public sealed class ColorPicker : Field<ColorPicker>
{
    ColorPicker(string name) : base(name) { InputType = "color"; }
    public static ColorPicker Make(string name) => new(name);
    public string Format { get; private set; } = "hex";
    public ColorPicker Hex() { Format = "hex"; return this; }
    public ColorPicker Rgb() { Format = "rgb"; return this; }
    public ColorPicker Rgba() { Format = "rgba"; return this; }
    public ColorPicker Hsl() { Format = "hsl"; return this; }
    static readonly Dictionary<string, Rx> Patterns = new()
    {
        ["hex"] = new(@"^#(?:[0-9a-fA-F]{3}){1,2}$"),
        ["rgb"] = new(@"^rgb\(\s*\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3}\s*\)$"),
        ["rgba"] = new(@"^rgba\(\s*\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3}\s*,\s*(?:0|1|0?\.\d+)\s*\)$"),
        ["hsl"] = new(@"^hsl\(\s*\d{1,3}(?:deg)?\s*,\s*\d{1,3}%\s*,\s*\d{1,3}%\s*\)$"),
    };
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state) =>
        IsEmpty(value) || Patterns[Format].IsMatch(value.Trim()) ? base.ValidateValue(value, state) : Message("color", $"Enter a valid {Format} color.");
}

/// <summary>A range slider (min, max, step); Dual() gives two handles and a JSON array [from, to].</summary>
public sealed class Slider : Field<Slider>
{
    Slider(string name) : base(name) { InputType = "slider"; Minimum = 0; Maximum = 100; StepValue = "1"; DefaultValue = "0"; }
    public static Slider Make(string name) => new(name);
    public bool IsDual { get; private set; }
    public bool HasTooltips { get; private set; }
    public bool HasPips { get; private set; }
    public Slider Range(decimal min, decimal max)
    {
        if (max <= min) throw new ArgumentException("max must be greater than min.");
        var initial = DefaultValue == Format(Minimum!.Value);
        Minimum = min; Maximum = max;
        if (initial) DefaultValue = Format(min);
        if (IsDual) Dual();
        return this;
    }
    public Slider Step(decimal step) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step); StepValue = step.ToString(CultureInfo.InvariantCulture); return this; }
    public Slider Dual(bool dual = true) { IsDual = dual; DefaultValue = dual ? FieldState.WriteList([Format(Minimum!.Value), Format(Maximum!.Value)]) : ""; return this; }
    public Slider Tooltips(bool tooltips = true) { HasTooltips = tooltips; return this; }
    public Slider Pips(bool pips = true) { HasPips = pips; return this; }
    static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    public IReadOnlyList<decimal> Values(string value)
    {
        var items = IsDual ? FieldState.ReadList(value) : string.IsNullOrEmpty(value) ? [] : [value];
        return items.Select(v => decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
    }
    public override Type ItemValueType => IsDual ? typeof(System.Text.Json.JsonElement) : typeof(decimal?);
    public override string ReadValue(object? value) => IsDual ? FieldState.FromList(value) : base.ReadValue(value);
    public override object? ConvertValue(string value, Type type) => IsDual ? FieldState.ToList(value, type) : base.ConvertValue(value, type);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        IReadOnlyList<decimal> values;
        try { values = Values(value); }
        catch (Exception e) when (e is FormatException or OverflowException or System.Text.Json.JsonException) { return Message("numeric", "Enter a valid number."); }
        if (IsDual && values.Count is not (0 or 2) || IsDual && values.Count == 2 && values[0] > values[1]) return Message("range", "Choose a valid range.");
        foreach (var number in values)
        {
            if (number < Minimum) return Message("min", $"{ValidationName} must be at least {Format(Minimum!.Value)}.");
            if (number > Maximum) return Message("max", $"{ValidationName} must be at most {Format(Maximum!.Value)}.");
        }
        return null;
    }
}

/// <summary>A code editor: a monospace textarea with line numbers and a language label.</summary>
public sealed class CodeEditor : Field<CodeEditor>
{
    CodeEditor(string name) : base(name) { InputType = "code"; }
    public static CodeEditor Make(string name) => new(name);
    public string? LanguageName { get; private set; }
    public CodeEditor Language(string language) { LanguageName = language; return this; }
}

/// <summary>Tags typed into a pillbox. State is a JSON array, or text joined by Separator(",").</summary>
public sealed class TagsInput : Field<TagsInput>
{
    TagsInput(string name) : base(name) { InputType = "tags"; DefaultValue = "[]"; }
    public static TagsInput Make(string name) => new(name);
    public string? SeparatorValue { get; private set; }
    public IReadOnlyList<string> SuggestionValues { get; private set; } = [];
    public IReadOnlyList<string> SplitKeyValues { get; private set; } = ["Enter"];
    public bool IsReorderable { get; private set; }
    public string? TagPrefixText { get; private set; }
    public string? TagSuffixText { get; private set; }
    public string ColorName { get; private set; } = "primary";
    public int? MaximumItems { get; private set; }
    public TagsInput Separator(string separator = ",") { ArgumentException.ThrowIfNullOrEmpty(separator); SeparatorValue = separator; DefaultValue = ""; return this; }
    public TagsInput Suggestions(params string[] suggestions) { SuggestionValues = suggestions; return this; }
    /// <summary>Keys that end a tag, besides Enter: "Tab", " ", ",".</summary>
    public TagsInput SplitKeys(params string[] keys) { SplitKeyValues = ["Enter", .. keys]; return this; }
    public TagsInput Reorderable(bool reorderable = true) { IsReorderable = reorderable; return this; }
    public TagsInput TagPrefix(string prefix) { TagPrefixText = prefix; return this; }
    public TagsInput TagSuffix(string suffix) { TagSuffixText = suffix; return this; }
    public TagsInput Color(string color) { ColorName = CheckName(color); return this; }
    public TagsInput MaxItems(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); MaximumItems = count; return this; }
    public override Type ItemValueType => SeparatorValue is null ? typeof(System.Text.Json.JsonElement) : typeof(string);
    public List<string> Tags(string value) => FieldState.ReadList(value, SeparatorValue);
    public override bool IsEmpty(string value) => base.IsEmpty(value) || (SafeTags(value)?.Count ?? 1) == 0;
    List<string>? SafeTags(string value) { try { return Tags(value); } catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { return null; } }
    public override string ReadValue(object? value) => SeparatorValue is null ? FieldState.FromList(value) : value is string text && !text.TrimStart().StartsWith('[') ? text : string.Join(SeparatorValue, FieldState.ReadList(FieldState.FromList(value)));
    protected override string DefaultState(object? value) => ReadValue(value);
    public override object? ConvertValue(string value, Type type) => FieldState.ToList(value, type, SeparatorValue);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        if (SafeTags(value) is not { } tags) return Message("array", "Enter a valid list of tags.");
        if (tags.Any(t => t.Length > (MaximumLength ?? 255))) return Message("max", $"Each tag must be at most {MaximumLength ?? 255} characters.");
        if (SeparatorValue is not null && tags.Any(t => t.Contains(SeparatorValue))) return Message("array", "Enter a valid list of tags.");
        if (tags.Distinct(StringComparer.OrdinalIgnoreCase).Count() != tags.Count) return Message("distinct", "Each tag can only be added once.");
        if (MaximumItems is { } max && tags.Count > max) return Message("max_items", $"Add at most {max} tags.");
        return null;
    }
}

/// <summary>Editable key-value rows; the state is a JSON object.</summary>
public sealed class KeyValue : Field<KeyValue>
{
    KeyValue(string name) : base(name) { InputType = "key-value"; DefaultValue = "{}"; }
    public static KeyValue Make(string name) => new(name);
    public string KeyLabelText { get; private set; } = "Key";
    public string ValueLabelText { get; private set; } = "Value";
    public string? KeyPlaceholderText { get; private set; }
    public string? ValuePlaceholderText { get; private set; }
    public string AddActionLabelText { get; private set; } = "Add row";
    public bool IsReorderable { get; private set; }
    public bool IsAddable { get; private set; } = true;
    public bool IsDeletable { get; private set; } = true;
    public bool AreKeysEditable { get; private set; } = true;
    public bool AreValuesEditable { get; private set; } = true;
    public KeyValue KeyLabel(string label) { KeyLabelText = label; return this; }
    public KeyValue ValueLabel(string label) { ValueLabelText = label; return this; }
    public KeyValue KeyPlaceholder(string text) { KeyPlaceholderText = text; return this; }
    public KeyValue ValuePlaceholder(string text) { ValuePlaceholderText = text; return this; }
    public KeyValue AddActionLabel(string label) { AddActionLabelText = label; return this; }
    public KeyValue Reorderable(bool reorderable = true) { IsReorderable = reorderable; return this; }
    public KeyValue Addable(bool addable = true) { IsAddable = addable; return this; }
    public KeyValue Deletable(bool deletable = true) { IsDeletable = deletable; return this; }
    public KeyValue EditableKeys(bool editable = true) { AreKeysEditable = editable; return this; }
    public KeyValue EditableValues(bool editable = true) { AreValuesEditable = editable; return this; }
    public override Type ItemValueType => typeof(System.Text.Json.JsonElement);
    public List<KeyValuePair<string, string>> Pairs(string value) => FieldState.ReadObject(value);
    public override bool IsEmpty(string value) => base.IsEmpty(value);
    public override string ReadValue(object? value) => FieldState.FromObject(value);
    protected override string DefaultState(object? value) => FieldState.FromObject(value);
    public override object? ConvertValue(string value, Type type) => FieldState.ToObject(value, type);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        List<KeyValuePair<string, string>> pairs;
        try { pairs = Pairs(value); }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { return Message("array", "Enter valid key-value pairs."); }
        if (pairs.Any(p => string.IsNullOrWhiteSpace(p.Key))) return Message("key", $"Each {KeyLabelText.ToLowerInvariant()} is required.");
        if (pairs.Any(p => p.Key.Length > 255 || p.Value.Length > (MaximumLength ?? 10000))) return Message("max", "An entry is too long.");
        if (!IsAddable && !AreKeysEditable)
        {
            var allowed = FieldState.ReadObject(DefaultValue).Select(p => p.Key).ToHashSet();
            if (pairs.Any(p => !allowed.Contains(p.Key))) return Message("key", "These keys cannot be changed.");
        }
        return null;
    }
}
