using DotBlaze.Support;

namespace DotBlaze.Tables.Filters;

public sealed class SelectFilter : BaseFilter
{
    public IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();
    /// <summary>The model property compared with the chosen option; defaults to the filter name.</summary>
    public string AttributeName { get; private set; }
    SelectFilter(string name) : base(name) { AttributeName = name; }
    public static SelectFilter Make(string name) => new(name);
    public SelectFilter Options(IReadOnlyDictionary<string, string> choices) { Choices = new Dictionary<string, string>(choices); return this; }
    public SelectFilter Attribute(string property) { AttributeName = property; return this; }
    public override string? Validate(IReadOnlyDictionary<string, string> state) =>
        state.GetValueOrDefault(Name, "") is { Length: > 0 } value && !Choices.ContainsKey(value) ? "Invalid filter option." : null;
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) =>
        state.GetValueOrDefault(Name, "") is { Length: > 0 } value ? [LabelText + ": " + Choices.GetValueOrDefault(value, value)] : [];
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state)
    {
        var value = state.GetValueOrDefault(Name, "");
        var type = PropertyPath.Resolve(typeof(T), AttributeName)[^1].PropertyType;
        return PropertyPath.WhereEquals(query, AttributeName, PropertyPath.Convert(value, type));
    }
}
