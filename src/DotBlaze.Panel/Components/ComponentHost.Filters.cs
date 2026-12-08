using System.Text.Json;
using DotBlaze.Tables.Filters;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    ComponentTableState NewTable(TableDefinition table)
    {
        var state = new ComponentTableState
        {
            Filters = table.Settings.FilterDefinitions.SelectMany(f => f.DefaultState).ToDictionary(p => p.Key, p => p.Value),
            Toggled = table.Settings.ColumnDefinitions.Where(c => c.IsToggleable && !c.IsToggledHiddenByDefault).Select(c => c.Name).ToList(),
            ColumnSearches = table.Settings.ColumnDefinitions.Where(c => c.IsIndividuallySearchable).ToDictionary(c => c.Name, _ => "")
        };
        foreach (var filter in table.Settings.FilterDefinitions)
        {
            if (filter is SelectFilter { IsMultiple: true }) state.FilterLists[filter.Name] = state.Filters.GetValueOrDefault(filter.Name, "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (filter is QueryBuilder) state.QueryRules[filter.Name] = (QueryBuilder.Parse(state.Filters.GetValueOrDefault(filter.Name, "")) ?? [])
                .SelectMany((group, i) => group.Select(r => new Dictionary<string, string> { ["g"] = i.ToString(), ["c"] = r.Constraint, ["o"] = r.Operator, ["v"] = r.Value, ["v2"] = r.Value2 })).ToList();
        }
        state.AppliedFilters = new(state.Filters);
        return state;
    }

    static void SyncFilters(TableDefinition table, ComponentTableState state)
    {
        if (state.FilterLists is null || state.QueryRules is null || state.AppliedFilters is null || state.ColumnSearches is null || state.Toggled is null || state.Group is null) throw new LiveException("Invalid table state.");
        foreach (var (name, values) in state.FilterLists)
        {
            if (values is null || values.Count > 1000 || values.Any(v => v is null) || !table.Settings.FilterDefinitions.OfType<SelectFilter>().Any(f => f.Name == name && f.IsMultiple)) throw new LiveException("Invalid multiple filter.");
            state.Filters[name] = string.Join(',', values.Distinct());
        }
        foreach (var (name, rules) in state.QueryRules)
        {
            var builder = table.Settings.FilterDefinitions.OfType<QueryBuilder>().SingleOrDefault(f => f.Name == name) ?? throw new LiveException("Unknown query builder.");
            if (rules is null || rules.Count > QueryBuilder.MaxRules || rules.Any(r => r is null || r.Values.Any(v => v is null))) throw new LiveException("Invalid query rules.");
            state.Filters[name] = QueryBuilder.Serialize(rules.GroupBy(r => r.GetValueOrDefault("g", "0")).Select(g => g.Select(r => new QueryRule(r.GetValueOrDefault("c", ""), r.GetValueOrDefault("o", ""), r.GetValueOrDefault("v", ""), r.GetValueOrDefault("v2", "")))));
            if (builder.Validate(state.Filters) is { } error) throw new LiveException(error);
        }
        if (state.ColumnSearches.Any(p => p.Value is null || p.Value.Length > 200 || !table.Settings.ColumnDefinitions.Any(c => c.Name == p.Key && c.IsIndividuallySearchable))) throw new LiveException("Invalid column search.");
        if (state.Toggled.Any(n => !table.Settings.ColumnDefinitions.Any(c => c.Name == n && c.IsToggleable))) throw new LiveException("Invalid column selection.");
        if (state.Group.Length > 0 && state.Group != "-" && !table.Settings.GroupDefinitions.Any(g => g.Attribute == state.Group)) throw new LiveException("Invalid table group.");
    }

    void FilterAction(string method, IReadOnlyList<JsonElement> args)
    {
        string Arg(int i) => i < args.Count && args[i].ValueKind == JsonValueKind.String ? args[i].GetString()! : throw new LiveException("Invalid filter argument.");
        var name = Arg(0);
        var table = Tables.GetValueOrDefault(name) ?? throw new AuthorizationException();
        var state = State.Tables[name];
        switch (method)
        {
            case "$components_applyfilters": SyncFilters(table, state); state.AppliedFilters = new(state.Filters); break;
            case "$components_resetfilters":
                var defaults = NewTable(table);
                state.Filters = defaults.Filters; state.FilterLists = defaults.FilterLists; state.QueryRules = defaults.QueryRules; state.AppliedFilters = defaults.AppliedFilters;
                break;
            case "$components_AddQueryRule":
            {
                var builder = table.Settings.FilterDefinitions.OfType<QueryBuilder>().SingleOrDefault(f => f.Name == Arg(1)) ?? throw new AuthorizationException();
                var constraint = builder.Find(Arg(3)) ?? throw new AuthorizationException();
                if (!args[2].TryGetInt32(out var group) || group < 0 || group >= QueryBuilder.MaxGroups) throw new LiveException("Invalid group.");
                var rules = state.QueryRules[builder.Name];
                if (rules.Count >= QueryBuilder.MaxRules || group > rules.Select(r => r["g"]).Distinct().Count()) throw new LiveException("Too many query rules.");
                rules.Add(new() { ["g"] = group.ToString(), ["c"] = constraint.Name, ["o"] = constraint.Operators.Keys.First(), ["v"] = "", ["v2"] = "" });
                SyncFilters(table, state); break;
            }
            case "$components_RemoveQueryRule":
            {
                if (!state.QueryRules.TryGetValue(Arg(1), out var rules) || !args[2].TryGetInt32(out var index) || index < 0 || index >= rules.Count) throw new LiveException("Invalid rule.");
                rules.RemoveAt(index);
                var groups = rules.Select(r => r["g"]).Distinct().ToList();
                foreach (var rule in rules) rule["g"] = groups.IndexOf(rule["g"]).ToString();
                SyncFilters(table, state); break;
            }
        }
        state.Page = 1; state.Selected.Clear();
    }
}
