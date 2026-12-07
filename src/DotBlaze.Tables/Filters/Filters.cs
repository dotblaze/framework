using System.Linq.Expressions;
using DotBlaze.Forms.Components;
using DotBlaze.Support;

namespace DotBlaze.Tables.Filters;

/// <summary>
/// A three-state filter: all records (blank), true or false. For a boolean property it compares the value;
/// with Nullable() it checks whether a nullable property (such as VerifiedAt) is filled. Queries(...) customizes each state.
/// </summary>
public sealed class TernaryFilter : BaseFilter
{
    TernaryFilter(string name) : base(name) { AttributeName = name; }
    public static TernaryFilter Make(string name) => new(name);
    public string AttributeName { get; private set; }
    public bool IsNullable { get; private set; }
    public string PlaceholderText { get; private set; } = "All";
    public string TrueLabelText { get; private set; } = "Yes";
    public string FalseLabelText { get; private set; } = "No";
    public Delegate? TrueQuery { get; private set; }
    public Delegate? FalseQuery { get; private set; }
    public Delegate? BlankQuery { get; private set; }
    public TernaryFilter Attribute(string property) { AttributeName = property; return this; }
    /// <summary>Filters a nullable property by whether it has a value ("Verified" = VerifiedAt is not null).</summary>
    public TernaryFilter Nullable(bool nullable = true) { IsNullable = nullable; return this; }
    public TernaryFilter Placeholder(string text) { PlaceholderText = text; return this; }
    public TernaryFilter TrueLabel(string text) { TrueLabelText = text; return this; }
    public TernaryFilter FalseLabel(string text) { FalseLabelText = text; return this; }
    /// <summary>Custom queries for the true, false and blank states.</summary>
    public TernaryFilter Queries<TModel>(Func<Query<TModel>, Query<TModel>> @true, Func<Query<TModel>, Query<TModel>> @false, Func<Query<TModel>, Query<TModel>>? blank = null)
        where TModel : Model<TModel>, new()
    { TrueQuery = @true; FalseQuery = @false; BlankQuery = blank; return this; }
    public override string? Validate(IReadOnlyDictionary<string, string> state) => state.GetValueOrDefault(Name, "") is "" or "true" or "false" ? null : "Invalid filter option.";
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) => state.GetValueOrDefault(Name, "") switch
    {
        "true" => [LabelText + ": " + TrueLabelText], "false" => [LabelText + ": " + FalseLabelText], _ => []
    };
    public override bool IsActive(IReadOnlyDictionary<string, string> state) => state.GetValueOrDefault(Name, "") is "true" or "false" || BlankQuery is not null;
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state)
    {
        var value = state.GetValueOrDefault(Name, "");
        var custom = value switch { "true" => TrueQuery, "false" => FalseQuery, _ => BlankQuery };
        if (custom is not null) return custom is Func<Query<T>, Query<T>> typed ? typed(query) : throw new InvalidOperationException($"The queries of filter '{Name}' are not for {typeof(T).Name}.");
        if (value.Length == 0) return query;
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = PropertyPath.Access(parameter, AttributeName);
        Expression test = IsNullable || member.Type != typeof(bool) && member.Type != typeof(bool?)
            ? Expression.NotEqual(member, Expression.Constant(null, member.Type))
            : Expression.Equal(member, Expression.Constant(true, member.Type));
        if (value == "false") test = IsNullable || member.Type != typeof(bool) && member.Type != typeof(bool?)
            ? Expression.Equal(member, Expression.Constant(null, member.Type))
            : Expression.NotEqual(member, Expression.Constant(true, member.Type));
        return query.Where(Expression.Lambda<Func<T, bool>>(test, parameter));
    }
    public override IEnumerable<T> Apply<T>(IEnumerable<T> records, IReadOnlyDictionary<string, string> state)
    {
        var value = state.GetValueOrDefault(Name, "");
        if (value.Length == 0) return records;
        return records.Where(r =>
        {
            var current = PropertyPath.Read(r!, AttributeName);
            var on = current is bool b ? b : current is not null;
            return on == (value == "true");
        });
    }
}

/// <summary>
/// A filter with a checkbox or toggle (Filter.Make("featured").Toggle().Query(q =&gt; ...)), or with its own form fields
/// (Filter.Make("created").Schema(DatePicker.Make("CreatedFrom"), DatePicker.Make("CreatedUntil")).Query((q, data) =&gt; ...)).
/// Form field names are state keys, so they must be unique among the table's filters.
/// </summary>
public sealed class Filter : BaseFilter
{
    Filter(string name) : base(name) { }
    public static Filter Make(string name) => new(name);
    /// <summary>checkbox (default) or toggle; ignored when the filter has a schema.</summary>
    public string ControlType { get; private set; } = "checkbox";
    public IReadOnlyList<Field> SchemaFields { get; private set; } = [];
    public int SchemaColumns { get; private set; } = 1;
    public Func<IReadOnlyDictionary<string, string>, IReadOnlyList<string>>? IndicatorResolver { get; private set; }
    public Func<IEnumerable<object>, IReadOnlyDictionary<string, string>, IEnumerable<object>>? RecordsCallback { get; private set; }
    public Filter Toggle() { ControlType = "toggle"; return this; }
    public Filter Checkbox() { ControlType = "checkbox"; return this; }
    /// <summary>Form fields of the filter; their values are passed to Query((q, data) =&gt; ...).</summary>
    public Filter Schema(params Field[] fields)
    {
        foreach (var field in fields)
            if (field.Name == Name || !System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^[A-Za-z_][A-Za-z0-9_]*$")) throw new ArgumentException($"Invalid filter field name '{field.Name}'.", nameof(fields));
        SchemaFields = fields; return this;
    }
    public Filter Columns(int columns) { SchemaColumns = Math.Clamp(columns, 1, 4); return this; }
    /// <summary>The query when the checkbox/toggle is on.</summary>
    public Filter Query<TModel>(Func<Query<TModel>, Query<TModel>> query) where TModel : Model<TModel>, new() { QueryCallback = query; return this; }
    /// <summary>The query for the form data (field name to value; empty values included).</summary>
    public Filter Query<TModel>(Func<Query<TModel>, IReadOnlyDictionary<string, string>, Query<TModel>> query) where TModel : Model<TModel>, new() { QueryCallback = query; return this; }
    /// <summary>Filters in-memory records for tables with custom data.</summary>
    public Filter Records(Func<IEnumerable<object>, IReadOnlyDictionary<string, string>, IEnumerable<object>> filter) { RecordsCallback = filter; return this; }
    /// <summary>The active-filter badges for the current data.</summary>
    public Filter IndicateUsing(Func<IReadOnlyDictionary<string, string>, IReadOnlyList<string>> indicators) { IndicatorResolver = indicators; return this; }
    public Filter Indicator(string indicator) => IndicateUsing(_ => [indicator]);

    public override IReadOnlyList<string> StateKeys => SchemaFields.Count == 0 ? [Name] : [Name, .. SchemaFields.Select(f => f.Name)];
    IReadOnlyDictionary<string, string> Data(IReadOnlyDictionary<string, string> state) =>
        SchemaFields.Count == 0 ? new Dictionary<string, string> { [Name] = state.GetValueOrDefault(Name, "") } : SchemaFields.ToDictionary(f => f.Name, f => state.GetValueOrDefault(f.Name, ""));
    public override bool IsActive(IReadOnlyDictionary<string, string> state) => SchemaFields.Count == 0
        ? state.GetValueOrDefault(Name, "") is "true" or "1" or "on"
        : SchemaFields.Any(f => state.GetValueOrDefault(f.Name, "") is { Length: > 0 } value && value != "false");
    public override string? Validate(IReadOnlyDictionary<string, string> state)
    {
        if (SchemaFields.Count == 0) return state.GetValueOrDefault(Name, "") is "" or "true" or "false" or "1" or "0" or "on" ? null : "Invalid filter value.";
        var data = Data(state);
        foreach (var field in SchemaFields)
        {
            var value = data[field.Name];
            if (value.Length > 1000) return "Invalid filter value.";
            if (value.Length == 0) continue;
            if (field.InputType is "date" && !DateOnly.TryParseExact(value, "yyyy-MM-dd", out _)) return "Invalid filter value.";
            if (field.InputType is "datetime-local" && !DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) return "Invalid filter value.";
            if (field.InputType is "select" && !field.Choices.ContainsKey(value)) return "Invalid filter value.";
            if (field.InputType is "number" && !decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _)) return "Invalid filter value.";
        }
        return null;
    }
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state)
    {
        if (!IsActive(state)) return [];
        if (IndicatorResolver is not null) return IndicatorResolver(Data(state));
        if (SchemaFields.Count == 0) return [LabelText];
        return SchemaFields.Where(f => state.GetValueOrDefault(f.Name, "") is { Length: > 0 } v && v != "false")
            .Select(f => f.LabelText + ": " + (f.InputType == "select" ? f.Choices.GetValueOrDefault(state[f.Name], state[f.Name]) : f.InputType == "checkbox" ? "Yes" : state[f.Name])).ToArray();
    }
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state)
    {
        if (QueryCallback is null) return query;
        return QueryCallback is Func<Query<T>, Query<T>> simple ? simple(query) : Invoke(query, Data(state));
    }
    public override IEnumerable<T> Apply<T>(IEnumerable<T> records, IReadOnlyDictionary<string, string> state) =>
        RecordsCallback is null ? records : RecordsCallback(records.Cast<object>(), Data(state)).Cast<T>();
}
