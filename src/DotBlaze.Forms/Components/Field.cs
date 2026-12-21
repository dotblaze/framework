using System.Globalization;
using DotBlaze.Schemas;

namespace DotBlaze.Forms.Components;
using Component = global::DotBlaze.Schemas.Component;

/// <summary>
/// The base of every form field. A field reads its state from the record (<see cref="ReadValue"/>), renders it,
/// validates the submitted string state (<see cref="Validate"/> / <see cref="ValidateAsync"/>) and converts it back
/// to the model property type (<see cref="ConvertValue"/>). Fluent options live on <see cref="Field{TSelf}"/>.
/// </summary>
public abstract class Field : Component
{
    public string InputType { get; protected set; } = "text";
    public bool IsRequired { get; protected set; }
    public bool IsDisabled { get; protected set; }
    public bool IsReadOnly { get; protected set; }
    public bool IsLive { get; protected set; }
    /// <summary>Live updates are sent when the field loses focus (live(onBlur: true)).</summary>
    public bool IsLiveOnBlur { get; protected set; }
    public int? LiveDebounce { get; protected set; }
    public int? MinimumLength { get; protected set; }
    public int? MaximumLength { get; protected set; }
    public decimal? Minimum { get; protected set; }
    public decimal? Maximum { get; protected set; }
    public string? StepValue { get; protected set; }
    public string DefaultValue { get; protected set; } = "";
    public string? PlaceholderText { get; protected set; }
    public string? HelperTextValue { get; protected set; }
    public string? HintText { get; protected set; }
    public string? HintIconName { get; protected set; }
    public string? HintIconTooltip { get; protected set; }
    public string? HintColorName { get; protected set; }
    public bool IsLabelHidden { get; protected set; }
    public bool IsInlineLabel { get; protected set; }
    public string? PrefixText { get; protected set; }
    public string? SuffixText { get; protected set; }
    public string? PrefixIconName { get; protected set; }
    public string? SuffixIconName { get; protected set; }
    /// <summary>False when the field is shown and validated but never written to the record (dehydrated(false)).</summary>
    public bool IsDehydrated { get; protected set; } = true;
    public string? AutofocusValue { get; protected set; }
    /// <summary>Extra HTML attributes added to the field's input element (not the wrapper).</summary>
    public Dictionary<string, string> ExtraInputAttributeValues { get; } = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, string> Choices { get; protected set; } = new Dictionary<string, string>();
    /// <summary>The options for the current form state; a closure set with Options(state => ...) wins over static options.</summary>
    public virtual IReadOnlyDictionary<string, string> GetOptions(IReadOnlyDictionary<string, string> state) => OptionsResolver?.Invoke(state) ?? Choices;
    protected Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? OptionsResolver { get; set; }
    public Func<string, IReadOnlyDictionary<string, string>, string?>? Validator { get; protected set; }
    public Action<IDictionary<string, string>, string>? AfterUpdate { get; protected set; }
    /// <summary>Validation rules in the order they were added. Built-in type checks run before them.</summary>
    public List<FieldRule> Rules { get; } = [];
    /// <summary>Custom messages by rule key (required, email, max, unique...). ":attribute" is replaced by the field's name.</summary>
    public Dictionary<string, string> Messages { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The name used for this field in validation messages (validationAttribute), by default its label.</summary>
    public string? AttributeName { get; protected set; }
    public string ValidationName => AttributeName ?? LabelText;

    /// <summary>The type an item field converts to inside repeater and builder JSON (string, bool, decimal or a JSON element).</summary>
    public virtual Type ItemValueType => InputType switch { "checkbox" => typeof(bool), "number" => typeof(decimal?), _ => typeof(string) };
    public virtual string ReadValue(object? value) => Support.PropertyPath.Format(value);
    public virtual object? ConvertValue(string value, Type type) => Support.PropertyPath.Convert(value, type);
    /// <summary>Whether the state counts as empty for required and the other rules (JSON lists count "[]" as empty).</summary>
    public virtual bool IsEmpty(string value) => string.IsNullOrWhiteSpace(value) || value is "[]" or "{}" or "null";

    /// <summary>A validation message: the custom message for the rule key when one is set, otherwise the default.</summary>
    public string Message(string key, string fallback)
    {
        var text = Messages.GetValueOrDefault(key) ?? fallback;
        return text.Replace(":attribute", ValidationName, StringComparison.Ordinal);
    }

    /// <summary>Checks the field's own value format (email, number, options...). Runs after the required check.</summary>
    protected virtual string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        if (InputType == "checkbox" && IsRequired && value is not ("true" or "1" or "on")) return Message("accepted", $"{ValidationName} must be accepted.");
        if (IsEmpty(value)) return null;
        if (MinimumLength is { } min && value.Length < min) return Message("min", $"{ValidationName} must be at least {min} characters.");
        if (MaximumLength is { } max && value.Length > max) return Message("max", $"{ValidationName} must be at most {max} characters.");
        if (InputType == "select" && !GetOptions(state).ContainsKey(value)) return Message("in", "Choose an available option.");
        if (InputType == "email" && !System.Net.Mail.MailAddress.TryCreate(value, out _)) return Message("email", "Enter a valid email address.");
        if (InputType == "number")
        {
            if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return Message("numeric", "Enter a valid number.");
            if (Minimum is { } low && number < low) return Message("min", $"{ValidationName} must be at least {low.ToString(CultureInfo.InvariantCulture)}.");
            if (Maximum is { } high && number > high) return Message("max", $"{ValidationName} must be at most {high.ToString(CultureInfo.InvariantCulture)}.");
        }
        return null;
    }

    /// <summary>Validates the state synchronously: required, the field's own checks, then the synchronous rules.</summary>
    public virtual string? Validate(string value, IReadOnlyDictionary<string, string> state)
    {
        value ??= "";
        var context = new FieldRuleContext(this, value, state);
        if (IsRequired && IsEmpty(value)) return Message("required", $"{ValidationName} is required.");
        foreach (var rule in Rules.Where(r => r.Implicit && r.Check is not null))
            if (rule.Check!(context) is { } error) return error;
        if (ValidateValue(value, state) is { } invalid) return invalid;
        if (IsEmpty(value) && InputType != "checkbox") return Validator?.Invoke(value, state);
        foreach (var rule in Rules.Where(r => !r.Implicit && r.Check is not null))
            if (rule.Check!(context) is { } error) return error;
        return Validator?.Invoke(value, state);
    }

    /// <summary>Validates like <see cref="Validate"/>, then runs the rules that query the database (unique, exists).</summary>
    public virtual async Task<string?> ValidateAsync(string value, IReadOnlyDictionary<string, string> state)
    {
        if (Validate(value, state) is { } error) return error;
        if (IsEmpty(value ?? "")) return null;
        var context = new FieldRuleContext(this, value ?? "", state);
        foreach (var rule in Rules.Where(r => r.CheckAsync is not null))
            if (await rule.CheckAsync!(context) is { } problem) return problem;
        return null;
    }

    internal void AddRule(FieldRule rule) => Rules.Add(rule);
}

/// <summary>A validation rule of a field. Implicit rules also run when the value is empty (requiredIf, requiredWith).</summary>
public sealed record FieldRule(string Key, Func<FieldRuleContext, string?>? Check = null, Func<FieldRuleContext, Task<string?>>? CheckAsync = null, bool Implicit = false);

/// <summary>What a rule validates: the field, its string state and the whole form state.</summary>
public sealed record FieldRuleContext(Field Field, string Value, IReadOnlyDictionary<string, string> State)
{
    public string Fail(string key, string fallback) => Field.Message(key, fallback);
    public string Other(string name) => State.GetValueOrDefault(name, "");
}

/// <summary>The record a form is validated for, so rules like unique(ignoreRecord: true) can skip it.</summary>
public static class FormContext
{
    static readonly AsyncLocal<object?> current = new();
    /// <summary>The record being edited, or null on create and in forms without a record.</summary>
    public static object? Record => current.Value;
    public static IDisposable Enter(object? record)
    {
        var previous = current.Value;
        current.Value = record;
        return new Scope(() => current.Value = previous);
    }

    static readonly AsyncLocal<Func<object, Repeater, Task<IReadOnlyDictionary<string, object>>>?> relations = new();
    /// <summary>How the items of relationship repeaters are found: the records of a repeater of an owner, by key.</summary>
    internal static IDisposable UseRelations(Func<object, Repeater, Task<IReadOnlyDictionary<string, object>>> find)
    {
        var previous = relations.Value;
        relations.Value = find;
        return new Scope(() => relations.Value = previous);
    }
    internal static async Task<IReadOnlyDictionary<string, object>> Related(Repeater repeater) =>
        Record is { } owner && relations.Value is { } find ? await find(owner, repeater) : new Dictionary<string, object>();
    sealed class Scope(System.Action restore) : IDisposable { public void Dispose() => restore(); }
}
