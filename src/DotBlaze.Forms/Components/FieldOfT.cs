using System.Globalization;
using System.Text.RegularExpressions;
using DotBlaze.Support;

namespace DotBlaze.Forms.Components;

/// <summary>The fluent API shared by every field (Filament names): label, hint, affixes, state options and validation rules.</summary>
public abstract class Field<TSelf> : Field where TSelf : Field<TSelf>
{
    protected Field(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])([A-Z])", " $1");
    }
    protected TSelf Self => (TSelf)this;

    // ---- label, hint and helper text ----
    public TSelf Label(string label) { LabelText = label; return Self; }
    /// <summary>Hides the label visually; it stays available to screen readers.</summary>
    public TSelf HiddenLabel(bool hidden = true) { IsLabelHidden = hidden; return Self; }
    /// <summary>Shows the label beside the input instead of above it.</summary>
    public TSelf InlineLabel(bool inline = true) { IsInlineLabel = inline; return Self; }
    public TSelf HelperText(string text) { HelperTextValue = text; return Self; }
    /// <summary>Text shown at the right of the label.</summary>
    public TSelf Hint(string text) { HintText = text; return Self; }
    public TSelf HintIcon(string icon, string? tooltip = null) { HintIconName = icon; HintIconTooltip = tooltip; return Self; }
    /// <summary>The hint's color: primary, gray, danger, success, warning, info or any panel color name.</summary>
    public TSelf HintColor(string color) { HintColorName = CheckName(color); return Self; }
    public TSelf Placeholder(string text) { PlaceholderText = text; return Self; }

    // ---- affixes ----
    public TSelf Prefix(string text) { PrefixText = text; return Self; }
    public TSelf Suffix(string text) { SuffixText = text; return Self; }
    public TSelf PrefixIcon(string icon) { PrefixIconName = icon; return Self; }
    public TSelf SuffixIcon(string icon) { SuffixIconName = icon; return Self; }

    // ---- state ----
    public TSelf Default(object? value) { DefaultValue = DefaultState(value); return Self; }
    protected virtual string DefaultState(object? value) => ReadValue(value);
    public TSelf Required(bool required = true) { IsRequired = required; return Self; }
    public TSelf Disabled(bool disabled = true) { IsDisabled = disabled; return Self; }
    /// <summary>Shows the value in a read-only input. The value is still submitted and saved.</summary>
    public TSelf ReadOnly(bool readOnly = true) { IsReadOnly = readOnly; return Self; }
    /// <summary>Sends every change to the server (after a debounce), or only when the field loses focus with onBlur.</summary>
    public TSelf Live(bool live = true, bool onBlur = false, int? debounce = null)
    {
        IsLive = live && !onBlur; IsLiveOnBlur = live && onBlur;
        if (debounce is < 0) throw new ArgumentOutOfRangeException(nameof(debounce));
        LiveDebounce = debounce; return Self;
    }
    public TSelf AfterStateUpdated(Action<IDictionary<string, string>, string> callback) { AfterUpdate = callback; return Self; }
    /// <summary>False keeps the field out of the saved data: it is validated but never written to the record.</summary>
    public TSelf Dehydrated(bool dehydrated = true) { IsDehydrated = dehydrated; return Self; }
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
    public TSelf Visible(bool visible) { IsVisible = _ => visible; return Self; }
    public TSelf Hidden(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = state => !condition(state); return Self; }
    public TSelf Autofocus(bool autofocus = true) { AutofocusValue = autofocus ? "autofocus" : null; return Self; }
    /// <summary>Extra HTML attributes for the input element itself (the wrapper takes ExtraAttributes).</summary>
    public TSelf ExtraInputAttributes(IReadOnlyDictionary<string, string> attributes)
    {
        foreach (var (name, value) in attributes)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_:][a-zA-Z0-9_:.-]*$") || name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || name.StartsWith("live:", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Attribute '{name}' is not allowed.", nameof(attributes));
            ExtraInputAttributeValues[name] = value;
        }
        return Self;
    }

    // ---- validation ----
    public TSelf MinLength(int length) { ArgumentOutOfRangeException.ThrowIfLessThan(length, 0); MinimumLength = length; return Self; }
    public TSelf MaxLength(int length) { ArgumentOutOfRangeException.ThrowIfLessThan(length, 1); MaximumLength = length; return Self; }
    public TSelf Length(int length) => MinLength(length).MaxLength(length);
    /// <summary>A custom rule: return an error message, or null when the value is valid. Rules run in the order added.</summary>
    public TSelf Rule(Func<string, IReadOnlyDictionary<string, string>, string?> rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        AddRule(new("custom", c => rule(c.Value, c.State))); return Self;
    }
    /// <summary>A custom rule that runs only on save (it may query the database).</summary>
    public TSelf Rule(Func<string, IReadOnlyDictionary<string, string>, Task<string?>> rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        AddRule(new("custom", CheckAsync: c => rule(c.Value, c.State))); return Self;
    }
    public TSelf ValidationMessages(IReadOnlyDictionary<string, string> messages) { foreach (var (key, text) in messages) Messages[key] = text; return Self; }
    /// <summary>The name of the field in validation messages, instead of its label.</summary>
    public TSelf ValidationAttribute(string name) { AttributeName = name; return Self; }

    /// <summary>Required when another field has one of the given values (any non-empty value when none are given).</summary>
    public TSelf RequiredIf(string field, params string[] values)
    {
        AddRule(new("required_if", c => !c.Field.IsEmpty(c.Value) ? null
            : (values.Length == 0 ? !string.IsNullOrWhiteSpace(c.Other(field)) : values.Contains(c.Other(field))) ? c.Fail("required_if", $"{c.Field.ValidationName} is required.") : null, Implicit: true));
        return Self;
    }
    /// <summary>Required unless another field has one of the given values.</summary>
    public TSelf RequiredUnless(string field, params string[] values)
    {
        AddRule(new("required_unless", c => !c.Field.IsEmpty(c.Value) || values.Contains(c.Other(field)) ? null : c.Fail("required_unless", $"{c.Field.ValidationName} is required."), Implicit: true));
        return Self;
    }
    /// <summary>Required when any of the other fields is filled.</summary>
    public TSelf RequiredWith(params string[] fields)
    {
        AddRule(new("required_with", c => !c.Field.IsEmpty(c.Value) || fields.All(f => string.IsNullOrWhiteSpace(c.Other(f)) || c.Other(f) is "[]" or "false") ? null
            : c.Fail("required_with", $"{c.Field.ValidationName} is required when {string.Join(" / ", fields)} is present."), Implicit: true));
        return Self;
    }
    /// <summary>Required when any of the other fields is empty.</summary>
    public TSelf RequiredWithout(params string[] fields)
    {
        AddRule(new("required_without", c => !c.Field.IsEmpty(c.Value) || fields.All(f => !string.IsNullOrWhiteSpace(c.Other(f))) ? null
            : c.Fail("required_without", $"{c.Field.ValidationName} is required when {string.Join(" / ", fields)} is empty."), Implicit: true));
        return Self;
    }
    public TSelf Email() { InputType = InputType == "text" ? "email" : InputType; AddRule(new("email", c => System.Net.Mail.MailAddress.TryCreate(c.Value, out var a) && a.Address == c.Value.Trim() ? null : c.Fail("email", "Enter a valid email address."))); return Self; }
    public TSelf Url() { AddRule(new("url", c => IsUrl(c.Value) ? null : c.Fail("url", "Enter a valid URL."))); return Self; }
    public TSelf Regex(string pattern)
    {
        var regex = new System.Text.RegularExpressions.Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(250));
        AddRule(new("regex", c => regex.IsMatch(c.Value) ? null : c.Fail("regex", $"{c.Field.ValidationName} format is invalid."))); return Self;
    }
    public TSelf AlphaDash() { AddRule(new("alpha_dash", c => System.Text.RegularExpressions.Regex.IsMatch(c.Value, "^[\\p{L}\\p{N}_-]+$") ? null : c.Fail("alpha_dash", $"{c.Field.ValidationName} may only contain letters, numbers, dashes and underscores."))); return Self; }
    public TSelf Numeric() { AddRule(new("numeric", c => decimal.TryParse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? null : c.Fail("numeric", "Enter a valid number."))); return Self; }
    public TSelf Integer() { AddRule(new("integer", c => long.TryParse(c.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) ? null : c.Fail("integer", $"{c.Field.ValidationName} must be an integer."))); return Self; }
    public TSelf MinValue(decimal value)
    {
        Minimum = value;
        AddRule(new("min_value", c => !decimal.TryParse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n >= value ? null : c.Fail("min", $"{c.Field.ValidationName} must be at least {value.ToString(CultureInfo.InvariantCulture)}.")));
        return Self;
    }
    public TSelf MaxValue(decimal value)
    {
        Maximum = value;
        AddRule(new("max_value", c => !decimal.TryParse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n <= value ? null : c.Fail("max", $"{c.Field.ValidationName} must be at most {value.ToString(CultureInfo.InvariantCulture)}.")));
        return Self;
    }
    public TSelf In(params string[] values) { AddRule(new("in", c => values.Contains(c.Value) ? null : c.Fail("in", $"The selected {c.Field.ValidationName} is invalid."))); return Self; }
    public TSelf NotIn(params string[] values) { AddRule(new("not_in", c => !values.Contains(c.Value) ? null : c.Fail("not_in", $"The selected {c.Field.ValidationName} is invalid."))); return Self; }
    /// <summary>Must equal another field's value.</summary>
    public TSelf Same(string field) { AddRule(new("same", c => c.Value == c.Other(field) ? null : c.Fail("same", $"{c.Field.ValidationName} must match {field}."))); return Self; }
    public TSelf Different(string field) { AddRule(new("different", c => c.Value != c.Other(field) ? null : c.Fail("different", $"{c.Field.ValidationName} must be different from {field}."))); return Self; }
    /// <summary>Must equal the "{Name}Confirmation" field (password / passwordConfirmation).</summary>
    public TSelf Confirmed()
    {
        AddRule(new("confirmed", c => c.Value == c.State.GetValueOrDefault(c.Field.Name + "Confirmation", c.State.GetValueOrDefault(c.Field.Name + "_confirmation", "")) ? null
            : c.Fail("confirmed", $"{c.Field.ValidationName} confirmation does not match."))); return Self;
    }
    /// <summary>A date before another field's date or a date expression (today, tomorrow, yesterday, now, 2026-01-31).</summary>
    public TSelf Before(string dateOrField) => CompareDate("before", dateOrField, d => d < 0, "before");
    public TSelf BeforeOrEqual(string dateOrField) => CompareDate("before_or_equal", dateOrField, d => d <= 0, "before or equal to");
    public TSelf After(string dateOrField) => CompareDate("after", dateOrField, d => d > 0, "after");
    public TSelf AfterOrEqual(string dateOrField) => CompareDate("after_or_equal", dateOrField, d => d >= 0, "after or equal to");
    TSelf CompareDate(string key, string other, Func<int, bool> accept, string words)
    {
        AddRule(new(key, c =>
        {
            if (!TryDate(c.Value, out var value)) return c.Fail("date", $"{c.Field.ValidationName} is not a valid date.");
            var reference = c.State.TryGetValue(other, out var state) ? state : other;
            if (!TryDate(reference, out var limit)) return c.State.ContainsKey(other) ? null : throw new FormatException($"'{other}' is not a date or a field name.");
            return accept(value.CompareTo(limit)) ? null : c.Fail(key, $"{c.Field.ValidationName} must be a date {words} {(c.State.ContainsKey(other) ? other : reference)}.");
        }));
        return Self;
    }
    /// <summary>The value must not exist yet in the model's column (by default the field name). ignoreRecord skips the edited record.</summary>
    public TSelf Unique<TModel>(string? column = null, bool ignoreRecord = false) where TModel : Model<TModel>, new()
    {
        var name = column ?? Name;
        AddRule(new("unique", CheckAsync: async c =>
        {
            var property = PropertyPath.Resolve(typeof(TModel), name).Single();
            var matches = await PropertyPath.WhereEquals(Model<TModel>.Query(), name, PropertyPath.Convert(c.Value, property.PropertyType)).Take(2).Get();
            var ignored = ignoreRecord && FormContext.Record is TModel record ? record.GetKey() : null;
            return matches.Any(m => ignored is null || !Equals(m.GetKey(), ignored)) ? c.Fail("unique", $"The {c.Field.ValidationName} has already been taken.") : null;
        }));
        return Self;
    }
    /// <summary>The value must exist in the model's column (by default the field name).</summary>
    public TSelf Exists<TModel>(string? column = null) where TModel : Model<TModel>, new()
    {
        var name = column ?? Name;
        AddRule(new("exists", CheckAsync: async c =>
        {
            var property = PropertyPath.Resolve(typeof(TModel), name).Single();
            object? value;
            try { value = PropertyPath.Convert(c.Value, property.PropertyType); }
            catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException) { return c.Fail("exists", $"The selected {c.Field.ValidationName} is invalid."); }
            return await PropertyPath.WhereEquals(Model<TModel>.Query(), name, value).Exists() ? null : c.Fail("exists", $"The selected {c.Field.ValidationName} is invalid.");
        }));
        return Self;
    }

    internal static bool IsUrl(string value) => Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;
    internal static bool TryDate(string value, out DateTime date)
    {
        var today = DateTime.Today;
        switch (value.Trim().ToLowerInvariant())
        {
            case "today": date = today; return true;
            case "tomorrow": date = today.AddDays(1); return true;
            case "yesterday": date = today.AddDays(-1); return true;
            case "now": date = DateTime.Now; return true;
        }
        if (TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out var time) && !value.Contains('-')) { date = DateTime.MinValue.Add(time.ToTimeSpan()); return true; }
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date);
    }
    internal static string CheckName(string value) => System.Text.RegularExpressions.Regex.IsMatch(value, "^[a-z][a-z0-9-]*$") ? value : throw new ArgumentException("Use a color name such as primary, danger or gray.");
}
