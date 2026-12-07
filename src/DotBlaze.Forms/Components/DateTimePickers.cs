using System.Globalization;

namespace DotBlaze.Forms.Components;

/// <summary>
/// The date and time pickers. State is ISO text: yyyy-MM-dd (date), yyyy-MM-ddTHH:mm[:ss] (date-time) or HH:mm[:ss] (time).
/// They use the browser's native inputs; Native(false) switches to the flatpickr calendar with DisplayFormat.
/// </summary>
public interface IDateTimeField
{
    bool IsNative { get; }
    bool HasDate { get; }
    bool HasTime { get; }
    bool HasSeconds { get; }
    string? MinDateValue { get; }
    string? MaxDateValue { get; }
    string? DisplayFormatValue { get; }
    IReadOnlyList<string> DisabledDateValues { get; }
    int? FirstDayOfWeekValue { get; }
}

public abstract class DateTimeField<TSelf> : Field<TSelf>, IDateTimeField where TSelf : DateTimeField<TSelf>
{
    protected DateTimeField(string name, string type) : base(name) { InputType = type; }
    public bool IsNative { get; private set; } = true;
    public bool HasDate => InputType != "time";
    public bool HasTime => InputType != "date";
    public bool HasSeconds { get; private set; } = true;
    public string? MinDateValue { get; private set; }
    public string? MaxDateValue { get; private set; }
    /// <summary>The display format of the non-native picker, in PHP/flatpickr tokens (d/m/Y H:i).</summary>
    public string? DisplayFormatValue { get; private set; }
    public IReadOnlyList<string> DisabledDateValues { get; private set; } = [];
    public int? FirstDayOfWeekValue { get; private set; }
    public bool IsClosedOnDateSelection { get; private set; }
    public TSelf Native(bool native = true) { IsNative = native; return Self; }
    public TSelf Seconds(bool seconds = true) { HasSeconds = seconds; return Self; }
    public TSelf MinDate(DateTime date) => MinDate(Format(date));
    public TSelf MaxDate(DateTime date) => MaxDate(Format(date));
    public TSelf MinDate(string date) { MinDateValue = Normalize(date); return Self; }
    public TSelf MaxDate(string date) { MaxDateValue = Normalize(date); return Self; }
    public TSelf DisplayFormat(string format) { DisplayFormatValue = format; return Self; }
    /// <summary>Alias of DisplayFormat (Filament's format() also sets the stored format; storage here is always ISO).</summary>
    public TSelf Format(string format) => DisplayFormat(format);
    public TSelf DisabledDates(params string[] dates) { DisabledDateValues = dates.Select(Normalize).ToArray(); return Self; }
    public TSelf FirstDayOfWeek(int day) { ArgumentOutOfRangeException.ThrowIfNegative(day); ArgumentOutOfRangeException.ThrowIfGreaterThan(day, 6); FirstDayOfWeekValue = day; return Self; }
    public TSelf CloseOnDateSelection(bool close = true) { IsClosedOnDateSelection = close; return Self; }

    string Normalize(string value) => TryDate(value, out var date) ? Format(date) : throw new FormatException($"'{value}' is not a date.");
    /// <summary>A date in this picker's state format.</summary>
    public string Format(DateTime value) => InputType switch
    {
        "date" => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        "time" => value.ToString(HasSeconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture),
        _ => value.ToString(HasSeconds ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)
    };
    public string NativeType => InputType;
    public bool TryParse(string value, out DateTime date)
    {
        date = default;
        if (InputType == "time")
        {
            if (!TimeOnly.TryParseExact(value, ["HH:mm", "HH:mm:ss", "H:mm", "H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
            date = DateTime.MinValue.Add(time.ToTimeSpan()); return true;
        }
        if (InputType == "date") return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        return DateTime.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
    public override string ReadValue(object? value) => value switch
    {
        null => "",
        DateTime date => Format(date),
        DateTimeOffset offset => Format(offset.LocalDateTime),
        DateOnly day => Format(day.ToDateTime(TimeOnly.MinValue)),
        TimeOnly time => Format(DateTime.MinValue.Add(time.ToTimeSpan())),
        TimeSpan span => Format(DateTime.MinValue.Add(span)),
        string text when TryParse(text, out var parsed) => Format(parsed),
        string text when DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var loose) => Format(loose),
        _ => base.ReadValue(value)
    };
    protected override string DefaultState(object? value) => ReadValue(value);
    public override object? ConvertValue(string value, Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (value.Length == 0) return target == type && type.IsValueType ? throw new FormatException("A date is required.") : null;
        if (!TryParse(value, out var date)) throw new FormatException("Invalid date.");
        if (target == typeof(string)) return Format(date);
        // Stored as UTC like the framework's own timestamps (PostgreSQL refuses unspecified kinds).
        if (target == typeof(DateTime)) return DateTime.SpecifyKind(date, DateTimeKind.Utc);
        if (target == typeof(DateOnly)) return DateOnly.FromDateTime(date);
        if (target == typeof(TimeOnly)) return TimeOnly.FromDateTime(date);
        if (target == typeof(TimeSpan)) return date.TimeOfDay;
        if (target == typeof(DateTimeOffset)) return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc));
        return base.ConvertValue(value, type);
    }
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        if (IsEmpty(value)) return null;
        if (!TryParse(value, out var date)) return Message("date", $"{ValidationName} is not a valid {(InputType == "time" ? "time" : "date")}.");
        if (MinDateValue is { } min && TryParse(min, out var low) && date < low) return Message("min_date", $"{ValidationName} must be on or after {min.Replace('T', ' ')}.");
        if (MaxDateValue is { } max && TryParse(max, out var high) && date > high) return Message("max_date", $"{ValidationName} must be on or before {max.Replace('T', ' ')}.");
        if (DisabledDateValues.Contains(Format(date))) return Message("disabled_date", $"{ValidationName} cannot be {Format(date)}.");
        return null;
    }
}

public sealed class DatePicker : DateTimeField<DatePicker>
{
    DatePicker(string name) : base(name, "date") { }
    public static DatePicker Make(string name) => new(name);
}

public sealed class DateTimePicker : DateTimeField<DateTimePicker>
{
    DateTimePicker(string name) : base(name, "datetime-local") { }
    public static DateTimePicker Make(string name) => new(name);
}

public sealed class TimePicker : DateTimeField<TimePicker>
{
    TimePicker(string name) : base(name, "time") { }
    public static TimePicker Make(string name) => new(name);
}
