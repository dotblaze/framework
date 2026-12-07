using System.Globalization;

namespace DotBlaze.Tables.Columns;

/// <summary>
/// A column users edit in place. The panel saves a change only for a declared, enabled column on a record the user may edit,
/// after the value passes the column's rules; then it converts the value to the property type and saves the record.
/// </summary>
public abstract class EditableColumn : Column
{
    protected EditableColumn(string name) : base(name) { }
    public override bool IsEditable => true;
    public bool IsDisabled { get; internal set; }
    public Func<object, bool>? DisabledResolver { get; internal set; }
    public List<string> RuleNames { get; } = [];
    public List<Func<string, string?>> CustomRules { get; } = [];
    public Func<object, object?, Task>? BeforeStateUpdatedCallback { get; internal set; }
    public Func<object, object?, Task>? AfterStateUpdatedCallback { get; internal set; }
    /// <summary>Saves the state instead of the default property assignment and record save.</summary>
    public Func<object, object?, Task>? UpdateStateCallback { get; internal set; }
    public bool IsDisabledFor(object record) => IsDisabled || DisabledResolver?.Invoke(record) == true;
    /// <summary>The submitted value as text for validation; booleans become "true"/"false".</summary>
    public virtual string Normalize(string value) => value;
    /// <summary>The state as the input's value.</summary>
    public virtual string InputValue(object record) => Support.PropertyPath.Format(State(record));
    bool HasRule(string rule) => RuleNames.Any(r => r == rule || r.StartsWith(rule + ":", StringComparison.Ordinal));
    protected virtual bool IsNumericInput => HasRule("numeric") || HasRule("integer");

    /// <summary>An error message, or null when the value passes the rules.</summary>
    public virtual string? Validate(string value)
    {
        if (value.Length > 10000) return "The value is too long.";
        var label = LabelText;
        if (value.Length == 0) return HasRule("required") ? $"{label} is required." : null;
        var numeric = decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number);
        foreach (var rule in RuleNames)
        {
            var (name, argument) = rule.Split(':', 2) is var parts && parts.Length == 2 ? (parts[0], parts[1]) : (rule, "");
            string? error = name switch
            {
                "required" => null,
                "numeric" => numeric ? null : $"{label} must be a number.",
                "integer" => numeric && number == decimal.Truncate(number) ? null : $"{label} must be an integer.",
                "email" => System.Net.Mail.MailAddress.TryCreate(value, out _) ? null : $"{label} must be a valid email address.",
                "url" => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? null : $"{label} must be a valid URL.",
                "in" => argument.Split(',').Contains(value) ? null : $"{label} is invalid.",
                "min" when IsNumericInput => numeric && number >= decimal.Parse(argument, CultureInfo.InvariantCulture) ? null : $"{label} must be at least {argument}.",
                "max" when IsNumericInput => numeric && number <= decimal.Parse(argument, CultureInfo.InvariantCulture) ? null : $"{label} may not be greater than {argument}.",
                "min" => value.Length >= int.Parse(argument, CultureInfo.InvariantCulture) ? null : $"{label} must be at least {argument} characters.",
                "max" => value.Length <= int.Parse(argument, CultureInfo.InvariantCulture) ? null : $"{label} may not be greater than {argument} characters.",
                _ => throw new InvalidOperationException($"Unknown column rule '{rule}'.")
            };
            if (error is not null) return error;
        }
        foreach (var custom in CustomRules) if (custom(value) is { } message) return message;
        return null;
    }
}

public static class EditableColumnExtensions
{
    static readonly HashSet<string> KnownRules = ["required", "numeric", "integer", "email", "url", "in", "min", "max"];
    public static T Disabled<T>(this T column, bool disabled = true) where T : EditableColumn { column.IsDisabled = disabled; return column; }
    public static T Disabled<T>(this T column, Func<object, bool> disabled) where T : EditableColumn { column.DisabledResolver = disabled; return column; }
    /// <summary>Validation rules: required, numeric, integer, email, url, in:a,b, min:n, max:n (a number for numeric values, else a length).</summary>
    public static T Rules<T>(this T column, params string[] rules) where T : EditableColumn
    {
        foreach (var rule in rules.SelectMany(r => r.Split('|', StringSplitOptions.RemoveEmptyEntries)))
        {
            var name = rule.Split(':', 2)[0];
            if (!KnownRules.Contains(name)) throw new ArgumentException($"Unknown column rule '{rule}'.", nameof(rules));
            if (name is "min" or "max" && !decimal.TryParse(rule.Split(':', 2).ElementAtOrDefault(1), NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                throw new ArgumentException($"Rule '{rule}' needs a number.", nameof(rules));
            column.RuleNames.Add(rule);
        }
        return column;
    }
    /// <summary>A custom rule returning an error message, or null when the value is valid.</summary>
    public static T Rule<T>(this T column, Func<string, string?> rule) where T : EditableColumn { column.CustomRules.Add(rule); return column; }
    public static T Required<T>(this T column) where T : EditableColumn => column.Rules("required");
    public static T BeforeStateUpdated<T>(this T column, Func<object, object?, Task> callback) where T : EditableColumn { column.BeforeStateUpdatedCallback = callback; return column; }
    public static T AfterStateUpdated<T>(this T column, Func<object, object?, Task> callback) where T : EditableColumn { column.AfterStateUpdatedCallback = callback; return column; }
    public static T UpdateStateUsing<T>(this T column, Func<object, object?, Task> callback) where T : EditableColumn { column.UpdateStateCallback = callback; return column; }
}

/// <summary>An inline select; the value must be one of the options.</summary>
public sealed class SelectColumn : EditableColumn
{
    SelectColumn(string name) : base(name) { }
    public static SelectColumn Make(string name) => new(name);
    public IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();
    public string? PlaceholderOption { get; private set; } = "Select an option";
    public SelectColumn Options(IReadOnlyDictionary<string, string> options) { Choices = new Dictionary<string, string>(options); return this; }
    /// <summary>The empty option's text; null removes the empty option.</summary>
    public SelectColumn SelectablePlaceholder(string? text) { PlaceholderOption = text; return this; }
    public override string? Validate(string value) =>
        value.Length > 0 && !Choices.ContainsKey(value) ? "Choose an available option." : base.Validate(value);
    public override string Format(object? value) => Formatter is not null ? Formatter(value) : Choices.GetValueOrDefault(Support.PropertyPath.Format(value), Support.PropertyPath.Format(value));
}

/// <summary>An inline switch for a boolean property.</summary>
public sealed class ToggleColumn : EditableColumn
{
    ToggleColumn(string name) : base(name) { }
    public static ToggleColumn Make(string name) => new(name);
    public string OnColorName { get; private set; } = "primary";
    public string OffColorName { get; private set; } = "gray";
    public string? OnIconName { get; private set; }
    public string? OffIconName { get; private set; }
    public ToggleColumn OnColor(string color) { OnColorName = color; return this; }
    public ToggleColumn OffColor(string color) { OffColorName = color; return this; }
    public ToggleColumn OnIcon(string icon) { OnIconName = icon; return this; }
    public ToggleColumn OffIcon(string icon) { OffIconName = icon; return this; }
    public override string Normalize(string value) => value is "true" or "1" or "on" ? "true" : value is "false" or "0" or "" ? "false" : value;
    public override string? Validate(string value) => value is "true" or "false" ? null : "Invalid value.";
    public bool IsOn(object record) => State(record) is true or "true" or "1" or 1 or 1L;
    public override string Format(object? value) => Formatter is not null ? Formatter(value) : value is true ? "Yes" : "No";
}

/// <summary>An inline checkbox for a boolean property.</summary>
public sealed class CheckboxColumn : EditableColumn
{
    CheckboxColumn(string name) : base(name) { Alignment = "center"; }
    public static CheckboxColumn Make(string name) => new(name);
    public override string Normalize(string value) => value is "true" or "1" or "on" ? "true" : value is "false" or "0" or "" ? "false" : value;
    public override string? Validate(string value) => value is "true" or "false" ? null : "Invalid value.";
    public bool IsChecked(object record) => State(record) is true or "true" or "1" or 1 or 1L;
    public override string Format(object? value) => Formatter is not null ? Formatter(value) : value is true ? "Yes" : "No";
}

/// <summary>An inline text input; type and rules validate what users type.</summary>
public sealed class TextInputColumn : EditableColumn
{
    TextInputColumn(string name) : base(name) { }
    public static TextInputColumn Make(string name) => new(name);
    /// <summary>text, number, email, url, tel, date, time or color.</summary>
    public string InputType { get; private set; } = "text";
    public string? StepValue { get; private set; }
    public TextInputColumn Type(string type)
    {
        if (type is not ("text" or "number" or "email" or "url" or "tel" or "date" or "time" or "color")) throw new ArgumentException("Unsupported input type.", nameof(type));
        InputType = type;
        if (type == "number" && !RuleNames.Contains("numeric")) RuleNames.Add("numeric");
        if (type == "email" && !RuleNames.Contains("email")) RuleNames.Add("email");
        return this;
    }
    public TextInputColumn Numeric() => Type("number");
    public TextInputColumn Step(string step) { StepValue = step; return this; }
    protected override bool IsNumericInput => InputType == "number" || base.IsNumericInput;
}
