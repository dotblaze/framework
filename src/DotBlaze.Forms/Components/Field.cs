using System.Net.Mail;
using DotBlaze.Schemas;

namespace DotBlaze.Forms.Components;
using Component = global::DotBlaze.Schemas.Component;

public abstract class Field : Component
{
    public string InputType { get; protected set; } = "text";
    public bool IsRequired { get; protected set; }
    public bool IsDisabled { get; protected set; }
    public bool IsLive { get; protected set; }
    public int? MaximumLength { get; protected set; }
    public decimal? Minimum { get; protected set; }
    public decimal? Maximum { get; protected set; }
    public string DefaultValue { get; protected set; } = "";
    public string? PlaceholderText { get; protected set; }
    public string? HelperTextValue { get; protected set; }
    public IReadOnlyDictionary<string, string> Choices { get; protected set; } = new Dictionary<string, string>();
    public Func<string, IReadOnlyDictionary<string, string>, string?>? Validator { get; protected set; }
    public Action<IDictionary<string, string>, string>? AfterUpdate { get; protected set; }

    public virtual string ReadValue(object? value) => Support.PropertyPath.Format(value);
    public virtual object? ConvertValue(string value, Type type) => Support.PropertyPath.Convert(value, type);
    public virtual string? Validate(string value, IReadOnlyDictionary<string, string> state)
    {
        if (IsRequired && string.IsNullOrWhiteSpace(value)) return $"{LabelText} is required.";
        if (IsRequired && InputType == "checkbox" && value is not ("true" or "1" or "on")) return $"{LabelText} must be accepted.";
        if (MaximumLength is { } max && value.Length > max) return $"{LabelText} must be at most {max} characters.";
        if (InputType == "select" && value.Length > 0 && !Choices.ContainsKey(value)) return "Choose an available option.";
        if (InputType == "email" && value.Length > 0 && !System.Net.Mail.MailAddress.TryCreate(value, out _)) return "Enter a valid email address.";
        if (InputType == "number" && value.Length > 0)
        {
            if (!decimal.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)) return "Enter a valid number.";
            if (Minimum is { } min && number < min) return $"{LabelText} must be at least {min}.";
            if (Maximum is { } limit && number > limit) return $"{LabelText} must be at most {limit}.";
        }
        return Validator?.Invoke(value, state);
    }
}

public abstract class Field<TSelf> : Field where TSelf : Field<TSelf>
{
    protected Field(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])([A-Z])", " $1");
    }
    TSelf Self => (TSelf)this;
    public TSelf Label(string label) { LabelText = label; return Self; }
    public TSelf Required(bool required = true) { IsRequired = required; return Self; }
    public TSelf Disabled(bool disabled = true) { IsDisabled = disabled; return Self; }
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
    public TSelf MaxLength(int length) { ArgumentOutOfRangeException.ThrowIfLessThan(length, 1); MaximumLength = length; return Self; }
    public TSelf Default(object? value) { DefaultValue = Support.PropertyPath.Format(value); return Self; }
    public TSelf Placeholder(string text) { PlaceholderText = text; return Self; }
    public TSelf HelperText(string text) { HelperTextValue = text; return Self; }
    public TSelf Live(bool live = true) { IsLive = live; return Self; }
    public TSelf AfterStateUpdated(Action<IDictionary<string, string>, string> callback) { AfterUpdate = callback; return Self; }
    public TSelf Rule(Func<string, IReadOnlyDictionary<string, string>, string?> rule) { Validator = rule; return Self; }
}
