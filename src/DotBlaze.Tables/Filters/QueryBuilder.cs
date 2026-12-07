using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using DotBlaze.Support;

namespace DotBlaze.Tables.Filters;

/// <summary>One rule of a query builder: constraint (property), operator and values.</summary>
public sealed record QueryRule(string Constraint, string Operator, string Value = "", string Value2 = "");

/// <summary>
/// Lets users build their own conditions from declared constraints, in groups: rules in a group must all match (and),
/// and a record matches when any group matches (or). The state is JSON (a list of groups of rules) in the filter's state key.
/// Only declared constraints and their operators are accepted, and values are converted to the property type, so user
/// input never reaches SQL as text.
/// </summary>
public sealed class QueryBuilder : BaseFilter
{
    public const int MaxGroups = 10, MaxRules = 20;
    QueryBuilder(string name) : base(name) { LabelText = "Query"; }
    public static QueryBuilder Make(string name = "queryBuilder") => new(name);
    public IReadOnlyList<Constraint> ConstraintDefinitions { get; private set; } = [];
    public QueryBuilder Constraints(params Constraint[] constraints)
    {
        if (constraints.Select(c => c.Name).Distinct().Count() != constraints.Length) throw new ArgumentException("Constraint names must be unique.", nameof(constraints));
        ConstraintDefinitions = constraints; return this;
    }
    public Constraint? Find(string name) => ConstraintDefinitions.SingleOrDefault(c => c.Name == name);

    /// <summary>Reads the groups of rules from the state, or null when the state is not valid JSON of the expected shape.</summary>
    public static List<List<QueryRule>>? Parse(string json)
    {
        if (json.Length == 0) return [];
        if (json.Length > 20000) return null;
        try
        {
            var groups = JsonSerializer.Deserialize<List<List<QueryRule>>>(json);
            return groups is null || groups.Any(g => g is null || g.Any(r => r is null || r.Constraint is null || r.Operator is null || r.Value is null || r.Value2 is null)) ? null : groups;
        }
        catch (JsonException) { return null; }
    }
    public static string Serialize(IEnumerable<IEnumerable<QueryRule>> groups) =>
        groups.Select(g => g.ToList()).Where(g => g.Count > 0).ToList() is { Count: > 0 } list ? JsonSerializer.Serialize(list) : "";

    public IReadOnlyList<IReadOnlyList<QueryRule>> Groups(IReadOnlyDictionary<string, string> state) => Parse(state.GetValueOrDefault(Name, "")) ?? [];

    public override string? Validate(IReadOnlyDictionary<string, string> state)
    {
        var groups = Parse(state.GetValueOrDefault(Name, ""));
        if (groups is null || groups.Count > MaxGroups || groups.Sum(g => g.Count) > MaxRules) return "Invalid query.";
        foreach (var rule in groups.SelectMany(g => g))
        {
            var constraint = Find(rule.Constraint);
            if (constraint is null || !constraint.Operators.ContainsKey(rule.Operator)) return "Invalid query.";
            if (constraint.ValidateValue(rule) is { } error) return error;
        }
        return null;
    }
    /// <summary>Complete rules only: rules still missing a value are ignored until users fill them in.</summary>
    IEnumerable<IReadOnlyList<QueryRule>> CompleteGroups(IReadOnlyDictionary<string, string> state) =>
        Groups(state).Select(g => (IReadOnlyList<QueryRule>)g.Where(r => Find(r.Constraint)!.IsComplete(r)).ToArray()).Where(g => g.Count > 0);
    public override bool IsActive(IReadOnlyDictionary<string, string> state) => CompleteGroups(state).Any();
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) =>
        CompleteGroups(state).Select(g => string.Join(" and ", g.Select(r => Find(r.Constraint)!.Describe(r)))).ToArray() is { Length: > 0 } groups
            ? [string.Join(" or ", groups)] : [];
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state)
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        Expression? any = null;
        foreach (var group in CompleteGroups(state))
        {
            Expression? all = null;
            foreach (var rule in group)
            {
                var test = Find(rule.Constraint)!.Build(parameter, rule);
                all = all is null ? test : Expression.AndAlso(all, test);
            }
            any = any is null ? all : Expression.OrElse(any, all!);
        }
        return any is null ? query : query.Where(Expression.Lambda<Func<T, bool>>(any, parameter));
    }
    public override IEnumerable<T> Apply<T>(IEnumerable<T> records, IReadOnlyDictionary<string, string> state)
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        Expression? any = null;
        foreach (var group in CompleteGroups(state))
        {
            Expression? all = null;
            foreach (var rule in group)
            {
                var test = Find(rule.Constraint)!.Build(parameter, rule, inMemory: true);
                all = all is null ? test : Expression.AndAlso(all, test);
            }
            any = any is null ? all : Expression.OrElse(any, all!);
        }
        if (any is null) return records;
        var predicate = Expression.Lambda<Func<T, bool>>(any, parameter).Compile();
        return records.Where(predicate);
    }
}

/// <summary>A query builder constraint: a property users can build rules for.</summary>
public abstract class Constraint
{
    protected Constraint(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_.]*$")) throw new ArgumentException("Use a property path.", nameof(name));
        Name = name; AttributeName = name;
        LabelText = System.Text.RegularExpressions.Regex.Replace(name.Split('.')[^1], "(?<=[a-z])([A-Z])", " $1");
    }
    public string Name { get; }
    public string AttributeName { get; internal set; }
    public string LabelText { get; internal set; }
    public string? IconName { get; internal set; }
    /// <summary>Operator key to label, in display order.</summary>
    public abstract IReadOnlyDictionary<string, string> Operators { get; }
    /// <summary>text, number, date, select or none: the kind of value input.</summary>
    public abstract string InputType { get; }
    public virtual bool HasSecondValue(string op) => op == "between";
    public virtual bool NeedsValue(string op) => true;
    public bool IsComplete(QueryRule rule) => !NeedsValue(rule.Operator) || rule.Value.Length > 0 && (!HasSecondValue(rule.Operator) || rule.Value2.Length > 0);
    public virtual string? ValidateValue(QueryRule rule) => rule.Value.Length > 500 || rule.Value2.Length > 500 ? "Invalid query." : null;
    public virtual string Describe(QueryRule rule) =>
        LabelText + " " + Operators[rule.Operator].ToLowerInvariant() + (NeedsValue(rule.Operator) ? " " + rule.Value + (HasSecondValue(rule.Operator) ? " and " + rule.Value2 : "") : "");
    public abstract Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false);

    protected Expression Member(ParameterExpression record) => PropertyPath.Access(record, AttributeName);
    protected static Expression Value(Expression member, object? value) => Expression.Convert(Expression.Constant(value), member.Type);
    /// <summary>For nullable members in memory, a null check before comparing.</summary>
    protected static Expression NotNull(Expression member) => !member.Type.IsValueType || Nullable.GetUnderlyingType(member.Type) is not null
        ? Expression.NotEqual(member, Expression.Constant(null, member.Type)) : Expression.Constant(true);
}

public static class ConstraintExtensions
{
    public static T Label<T>(this T constraint, string label) where T : Constraint { constraint.LabelText = label; return constraint; }
    public static T Attribute<T>(this T constraint, string property) where T : Constraint { constraint.AttributeName = property; return constraint; }
    public static T Icon<T>(this T constraint, string icon) where T : Constraint { constraint.IconName = icon; return constraint; }
}

/// <summary>Text rules: contains, starts with, ends with, equals (and their negations).</summary>
public sealed class TextConstraint : Constraint
{
    TextConstraint(string name) : base(name) { IconName = "heroicon-m-language"; }
    public static TextConstraint Make(string name) => new(name);
    static readonly Dictionary<string, string> operators = new()
    {
        ["contains"] = "Contains", ["notContains"] = "Does not contain", ["startsWith"] = "Starts with", ["endsWith"] = "Ends with",
        ["equals"] = "Equals", ["notEquals"] = "Does not equal", ["filled"] = "Is filled", ["blank"] = "Is blank"
    };
    public override IReadOnlyDictionary<string, string> Operators => operators;
    public override string InputType => "text";
    public override bool HasSecondValue(string op) => false;
    public override bool NeedsValue(string op) => op is not ("filled" or "blank");
    public override Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false)
    {
        var member = Member(record);
        if (member.Type != typeof(string)) throw new InvalidOperationException("Text constraints need string properties.");
        var filled = Expression.NotEqual(member, Expression.Constant(null, typeof(string)));
        var text = Expression.Constant(rule.Value);
        Expression Call(string method) => inMemory
            ? Expression.Call(member, method, Type.EmptyTypes, text, Expression.Constant(StringComparison.OrdinalIgnoreCase))
            : Expression.Call(member, method, Type.EmptyTypes, text);
        Expression Equal() => inMemory ? Expression.Call(typeof(string), nameof(string.Equals), Type.EmptyTypes, member, text, Expression.Constant(StringComparison.OrdinalIgnoreCase)) : Expression.Equal(member, text);
        return rule.Operator switch
        {
            "contains" => Expression.AndAlso(filled, Call(nameof(string.Contains))),
            "notContains" => Expression.OrElse(Expression.Not(filled), Expression.Not(Call(nameof(string.Contains)))),
            "startsWith" => Expression.AndAlso(filled, Call(nameof(string.StartsWith))),
            "endsWith" => Expression.AndAlso(filled, Call(nameof(string.EndsWith))),
            "equals" => Expression.AndAlso(filled, Equal()),
            "notEquals" => Expression.OrElse(Expression.Not(filled), Expression.Not(Equal())),
            "filled" => Expression.AndAlso(filled, Expression.NotEqual(member, Expression.Constant(""))),
            _ => Expression.OrElse(Expression.Not(filled), Expression.Equal(member, Expression.Constant("")))
        };
    }
}

/// <summary>Number rules: equals, greater than, less than, between (inclusive).</summary>
public sealed class NumberConstraint : Constraint
{
    NumberConstraint(string name) : base(name) { IconName = "heroicon-m-variable"; }
    public static NumberConstraint Make(string name) => new(name);
    static readonly Dictionary<string, string> operators = new()
    {
        ["equals"] = "Equals", ["notEquals"] = "Does not equal", ["gt"] = "Is greater than", ["gte"] = "Is at least",
        ["lt"] = "Is less than", ["lte"] = "Is at most", ["between"] = "Is between"
    };
    public override IReadOnlyDictionary<string, string> Operators => operators;
    public override string InputType => "number";
    static bool IsNumber(string value) => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _);
    public override string? ValidateValue(QueryRule rule) =>
        base.ValidateValue(rule) ?? (rule.Value.Length > 0 && !IsNumber(rule.Value) || rule.Value2.Length > 0 && !IsNumber(rule.Value2) ? "Enter a valid number." : null);
    public override Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false)
    {
        var member = Member(record);
        var type = Nullable.GetUnderlyingType(member.Type) ?? member.Type;
        object Convert(string value) => System.Convert.ChangeType(decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture), type, CultureInfo.InvariantCulture);
        var value = Value(member, Convert(rule.Value));
        Expression test = rule.Operator switch
        {
            "equals" => Expression.Equal(member, value),
            "notEquals" => Expression.NotEqual(member, value),
            "gt" => Expression.GreaterThan(member, value),
            "gte" => Expression.GreaterThanOrEqual(member, value),
            "lt" => Expression.LessThan(member, value),
            "lte" => Expression.LessThanOrEqual(member, value),
            _ => Expression.AndAlso(Expression.GreaterThanOrEqual(member, value), Expression.LessThanOrEqual(member, Value(member, Convert(rule.Value2))))
        };
        return inMemory && rule.Operator != "notEquals" ? Expression.AndAlso(NotNull(member), test) : test;
    }
}

/// <summary>Date rules: before, after, on, between (inclusive days).</summary>
public sealed class DateConstraint : Constraint
{
    DateConstraint(string name) : base(name) { IconName = "heroicon-m-calendar"; }
    public static DateConstraint Make(string name) => new(name);
    static readonly Dictionary<string, string> operators = new() { ["before"] = "Is before", ["after"] = "Is after", ["on"] = "Is on", ["between"] = "Is between" };
    public override IReadOnlyDictionary<string, string> Operators => operators;
    public override string InputType => "date";
    static bool IsDate(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    public override string? ValidateValue(QueryRule rule) =>
        base.ValidateValue(rule) ?? (rule.Value.Length > 0 && !IsDate(rule.Value) || rule.Value2.Length > 0 && !IsDate(rule.Value2) ? "Enter a valid date." : null);
    public override Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false)
    {
        var member = Member(record);
        var type = Nullable.GetUnderlyingType(member.Type) ?? member.Type;
        object Moment(string value, int addDays = 0)
        {
            var date = DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(addDays);
            if (type == typeof(DateOnly)) return date;
            if (type == typeof(DateTimeOffset)) return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            if (type == typeof(DateTime)) return date.ToDateTime(TimeOnly.MinValue);
            throw new InvalidOperationException("Date constraints need DateOnly, DateTime or DateTimeOffset properties.");
        }
        // Day boundaries: "after D" is from the next day, "on D" is [D, D+1), "between A and B" is [A, B+1).
        Expression From(string value, int days = 0) => Expression.GreaterThanOrEqual(member, Value(member, Moment(value, days)));
        Expression Until(string value, int days = 1) => Expression.LessThan(member, Value(member, Moment(value, days)));
        Expression test = rule.Operator switch
        {
            "before" => Until(rule.Value, 0),
            "after" => From(rule.Value, 1),
            "on" => Expression.AndAlso(From(rule.Value), Until(rule.Value)),
            _ => Expression.AndAlso(From(rule.Value), Until(rule.Value2))
        };
        return inMemory ? Expression.AndAlso(NotNull(member), test) : test;
    }
}

/// <summary>Boolean rules: is true, is false.</summary>
public sealed class BooleanConstraint : Constraint
{
    BooleanConstraint(string name) : base(name) { IconName = "heroicon-m-check-circle"; }
    public static BooleanConstraint Make(string name) => new(name);
    static readonly Dictionary<string, string> operators = new() { ["isTrue"] = "Is true", ["isFalse"] = "Is false" };
    public override IReadOnlyDictionary<string, string> Operators => operators;
    public override string InputType => "none";
    public override bool NeedsValue(string op) => false;
    public override bool HasSecondValue(string op) => false;
    public override Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false)
    {
        var member = Member(record);
        var on = Expression.Equal(member, Expression.Constant(true, member.Type));
        return rule.Operator == "isTrue" ? on : Expression.Not(on);
    }
}

/// <summary>Select rules: is / is not one of the declared options.</summary>
public sealed class SelectConstraint : Constraint
{
    SelectConstraint(string name) : base(name) { IconName = "heroicon-m-list-bullet"; }
    public static SelectConstraint Make(string name) => new(name);
    public IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();
    public SelectConstraint Options(IReadOnlyDictionary<string, string> options) { Choices = new Dictionary<string, string>(options); return this; }
    static readonly Dictionary<string, string> operators = new() { ["is"] = "Is", ["isNot"] = "Is not" };
    public override IReadOnlyDictionary<string, string> Operators => operators;
    public override string InputType => "select";
    public override bool HasSecondValue(string op) => false;
    public override string? ValidateValue(QueryRule rule) => rule.Value.Length > 0 && !Choices.ContainsKey(rule.Value) ? "Choose an available option." : base.ValidateValue(rule);
    public override string Describe(QueryRule rule) => LabelText + " " + Operators[rule.Operator].ToLowerInvariant() + " " + Choices.GetValueOrDefault(rule.Value, rule.Value);
    public override Expression Build(ParameterExpression record, QueryRule rule, bool inMemory = false)
    {
        var member = Member(record);
        var equal = Expression.Equal(member, Value(member, PropertyPath.Convert(rule.Value, member.Type)));
        return rule.Operator == "is" ? equal : Expression.Not(equal);
    }
}
