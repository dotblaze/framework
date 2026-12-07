using System.Linq.Expressions;
using DotBlaze.Support;

namespace DotBlaze.Tables.Filters;

/// <summary>
/// Filters by one option (or several with Multiple()). The state is the option key, or comma-separated keys when multiple.
/// Only declared options are accepted; Query(...) replaces the default "property equals / is one of" constraint.
/// </summary>
public sealed class SelectFilter : BaseFilter
{
    public IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();
    /// <summary>The model property compared with the chosen option; defaults to the filter name.</summary>
    public string AttributeName { get; private set; }
    public bool IsMultiple { get; private set; }
    public bool IsSearchable { get; private set; }
    public string PlaceholderText { get; private set; } = "All";
    SelectFilter(string name) : base(name) { AttributeName = name; }
    public static SelectFilter Make(string name) => new(name);
    public SelectFilter Options(IReadOnlyDictionary<string, string> choices)
    {
        if (choices.Keys.Any(k => k.Contains(','))) throw new ArgumentException("Option keys cannot contain commas.", nameof(choices));
        Choices = new Dictionary<string, string>(choices); return this;
    }
    /// <summary>Options from an enum: the member names as keys, "PendingReview" shown as "Pending review".</summary>
    public SelectFilter Options<TEnum>() where TEnum : struct, Enum =>
        Options(Enum.GetNames<TEnum>().ToDictionary(n => n, n => System.Text.RegularExpressions.Regex.Replace(n, "(?<=[a-z])([A-Z])", m => " " + m.Value.ToLowerInvariant())));
    public SelectFilter Attribute(string property) { AttributeName = property; return this; }
    public SelectFilter Multiple(bool multiple = true) { IsMultiple = multiple; return this; }
    /// <summary>Adds a search box over the options.</summary>
    public SelectFilter Searchable(bool searchable = true) { IsSearchable = searchable; return this; }
    public SelectFilter Placeholder(string text) { PlaceholderText = text; return this; }
    /// <summary>A custom constraint for the chosen option keys: <c>.Query((Query&lt;Post&gt; q, IReadOnlyList&lt;string&gt; values) =&gt; ...)</c>.</summary>
    public SelectFilter Query<TModel>(Func<Query<TModel>, IReadOnlyList<string>, Query<TModel>> query) where TModel : Model<TModel>, new() { QueryCallback = query; return this; }

    /// <summary>The chosen option keys.</summary>
    public IReadOnlyList<string> Values(IReadOnlyDictionary<string, string> state)
    {
        var value = state.GetValueOrDefault(Name, "");
        if (value.Length == 0) return [];
        return IsMultiple ? value.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray() : [value];
    }
    public override string? Validate(IReadOnlyDictionary<string, string> state)
    {
        var value = state.GetValueOrDefault(Name, "");
        if (value.Length > 4000) return "Invalid filter option.";
        if (!IsMultiple && value.Contains(',') && !Choices.ContainsKey(value)) return "Invalid filter option.";
        return Values(state).Any(v => !Choices.ContainsKey(v)) ? "Invalid filter option." : null;
    }
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) =>
        Values(state) is { Count: > 0 } values ? [LabelText + ": " + string.Join(" & ", values.Select(v => Choices.GetValueOrDefault(v, v)))] : [];
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state)
    {
        var values = Values(state);
        if (QueryCallback is not null) return Invoke(query, values);
        var type = PropertyPath.Resolve(typeof(T), AttributeName)[^1].PropertyType;
        if (values.Count == 1) return PropertyPath.WhereEquals(query, AttributeName, PropertyPath.Convert(values[0], type));
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        foreach (var value in values) list.Add(PropertyPath.Convert(value, type));
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = PropertyPath.Access(parameter, AttributeName);
        var contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [type], Expression.Constant(list), member);
        return query.Where(Expression.Lambda<Func<T, bool>>(contains, parameter));
    }
    public override IEnumerable<T> Apply<T>(IEnumerable<T> records, IReadOnlyDictionary<string, string> state)
    {
        var values = Values(state).ToHashSet();
        return records.Where(r => r is not null && values.Contains(PropertyPath.Format(PropertyPath.Read(r, AttributeName))));
    }
}
