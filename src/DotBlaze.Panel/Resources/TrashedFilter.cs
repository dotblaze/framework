namespace DotBlaze.Tables.Filters;

/// <summary>
/// Filament's TrashedFilter for soft-deleting models (ISoftDeletes): "Without trashed records" (default),
/// "With trashed records" or "Only trashed records". Pair it with RestoreAction and ForceDeleteAction.
/// </summary>
public sealed class TrashedFilter : BaseFilter
{
    public static readonly IReadOnlyDictionary<string, string> Choices = new Dictionary<string, string>
    {
        ["with"] = "With trashed records", ["only"] = "Only trashed records"
    };
    TrashedFilter(string name) : base(name) { }
    public static TrashedFilter Make(string name = "trashed") => new TrashedFilter(name).Label("Trashed records");
    public override string? Validate(IReadOnlyDictionary<string, string> state) =>
        state.GetValueOrDefault(Name, "") is { Length: > 0 } value && !Choices.ContainsKey(value) ? "Invalid filter option." : null;
    public override IReadOnlyList<string> Indicators(IReadOnlyDictionary<string, string> state) =>
        state.GetValueOrDefault(Name, "") is { Length: > 0 } value && Choices.TryGetValue(value, out var label) ? [label] : [];
    public override Query<T> Apply<T>(Query<T> query, IReadOnlyDictionary<string, string> state) => state.GetValueOrDefault(Name, "") switch
    {
        "with" => query.WithTrashed(),
        "only" => query.OnlyTrashed(),
        _ => query
    };
}
