using DotBlaze.Tables;
using DotBlaze.Tables.Filters;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel.Live;

// Table interaction: search, sorting, pagination, page size, grouping, column manager, filters (incl. query builder)
// and inline-editable columns.
public sealed partial class ResourcePageComponent
{
    /// <summary>"" (default), a page size or "all".</summary>
    [Url("perPage")] public string PerPage { get; set; } = "";
    /// <summary>"" (default group), "-" (no grouping) or a group attribute.</summary>
    [Url("group")] public string TableGroup { get; set; } = "";
    [Url("groupDirection")] public string GroupDirection { get; set; } = "asc";
    /// <summary>Searches of individually searchable columns.</summary>
    public Dictionary<string, string> ColumnSearches { get; set; } = [];
    /// <summary>The toggleable columns that are shown.</summary>
    public List<string> ToggledColumns { get; set; } = [];
    /// <summary>Selected options of multiple select filters (kept in FilterValues as comma-separated keys).</summary>
    public Dictionary<string, List<string>> FilterLists { get; set; } = [];
    /// <summary>Query builder rules per filter: g (group), c (constraint), o (operator), v and v2 (values). Kept in FilterValues as JSON.</summary>
    public Dictionary<string, List<Dictionary<string, string>>> QueryBuilderData { get; set; } = [];

    public void ApplySearch() { PageNumber = 1; SelectedRecords.Clear(); }
    public void SortBy(string column) { Descending = Sort == column && !Descending; Sort = column; PageNumber = 1; SelectedRecords.Clear(); }
    public void GoToPage(int page) { PageNumber = page; SelectedRecords.Clear(); }

    public override async Task Boot()
    {
        TableRequest.Use(() => new TableExtras(PerPage ?? "", TableGroup ?? "", GroupDirection == "desc", ColumnSearches));
        var request = Facade.Resolve<IHttpContextAccessor>().HttpContext?.Request;
        if (request is null || !HttpMethods.IsGet(request.Method) || PageKey.Length == 0) return;
        // First render: defaults and the URL state of filters, column searches and the column manager.
        await runtime.Initialize(PanelId, TenantKey);
        var (_, resource, route, _) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation != "list" || resource.TableDefinition is not { } table) return;
        ToggledColumns = table.ColumnDefinitions.Where(c => c.IsToggleable && !c.IsToggledHiddenByDefault).Select(c => c.Name).ToList();
        foreach (var filter in table.FilterDefinitions)
            foreach (var (key, value) in filter.DefaultState) FilterValues.TryAdd(key, value);
        foreach (var (key, value) in request.Query.Where(q => q.Key.StartsWith("search.", StringComparison.Ordinal)))
            ColumnSearches[key[7..]] = value.ToString();
        foreach (var column in table.ColumnDefinitions.Where(c => c.IsIndividuallySearchable)) ColumnSearches.TryAdd(column.Name, "");
        if (request.Query.Count == 0) await ApplyDefaultView(table);
        LoadFilterControls(table);
    }

    void LoadFilterControls(ITable table)
    {
        FilterLists.Clear();
        QueryBuilderData.Clear();
        foreach (var filter in table.FilterDefinitions)
        {
            var state = FilterValues.GetValueOrDefault(filter.Name, "");
            if (filter is SelectFilter { IsMultiple: true }) FilterLists[filter.Name] = state.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (filter is QueryBuilder)
                QueryBuilderData[filter.Name] = (QueryBuilder.Parse(state) ?? []).SelectMany((group, g) => group.Select(rule => new Dictionary<string, string>
                {
                    ["g"] = g.ToString(), ["c"] = rule.Constraint, ["o"] = rule.Operator, ["v"] = rule.Value, ["v2"] = rule.Value2
                })).ToList();
        }
    }

    async Task<(Resource Resource, ITable Table)> ListTable()
    {
        var (_, resource, route, _) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation != "list" || resource.TableDefinition is not { } table) throw new AuthorizationException();
        return (resource, table);
    }

    /// <summary>Copies multiple-select and query builder state into FilterValues, where the table reads (and validates) it.</summary>
    async Task SyncFilters(bool resetPage = true)
    {
        var (_, table) = await ListTable();
        if (FilterLists is null || QueryBuilderData is null) throw new LiveException("Filter state cannot be null.");
        foreach (var filter in table.FilterDefinitions)
        {
            if (filter is SelectFilter { IsMultiple: true } && FilterLists.TryGetValue(filter.Name, out var values))
                FilterValues[filter.Name] = string.Join(",", values.Where(v => v.Length > 0).Distinct());
            if (filter is QueryBuilder && QueryBuilderData.TryGetValue(filter.Name, out var rules))
                FilterValues[filter.Name] = QueryBuilder.Serialize(rules.GroupBy(r => r.GetValueOrDefault("g", "0")).Select(g => g.Select(r => new QueryRule(
                    r.GetValueOrDefault("c", ""), r.GetValueOrDefault("o", ""), r.GetValueOrDefault("v", ""), r.GetValueOrDefault("v2", "")))));
        }
        if (FilterLists.Keys.Concat(QueryBuilderData.Keys).Any(k => !table.FilterDefinitions.Any(f => f.Name == k))) throw new LiveException("Invalid filter.");
        if (resetPage) { PageNumber = 1; SelectedRecords.Clear(); }
    }
    public Task UpdatedFilterLists() => SyncFilters();
    public Task UpdatedQueryBuilderData() => SyncFilters();
    public void UpdatedPerPage() { PageNumber = 1; SelectedRecords.Clear(); }
    public void UpdatedTableGroup() { PageNumber = 1; SelectedRecords.Clear(); }
    public void UpdatedColumnSearches() { PageNumber = 1; SelectedRecords.Clear(); }

    /// <summary>Applies deferred filter changes.</summary>
    public Task ApplyTableFilters() => SyncFilters();

    /// <summary>Clears one filter (its active indicator's remove button).</summary>
    public async Task RemoveTableFilter(string name)
    {
        var (_, table) = await ListTable();
        var filter = table.FilterDefinitions.SingleOrDefault(f => f.Name == name) ?? throw new AuthorizationException();
        Clear(filter);
        PageNumber = 1; SelectedRecords.Clear();
    }
    /// <summary>Clears every filter (the "Reset" link).</summary>
    public async Task ResetTableFilters()
    {
        var (_, table) = await ListTable();
        foreach (var filter in table.FilterDefinitions.Where(f => !f.IsHidden)) Clear(filter);
        PageNumber = 1; SelectedRecords.Clear();
    }
    void Clear(BaseFilter filter)
    {
        foreach (var key in filter.StateKeys) FilterValues[key] = "";
        if (FilterLists.ContainsKey(filter.Name)) FilterLists[filter.Name] = [];
        if (QueryBuilderData.ContainsKey(filter.Name)) QueryBuilderData[filter.Name] = [];
    }

    public async Task AddQueryRule(string filter, int group, string constraint)
    {
        var (_, table) = await ListTable();
        var builder = table.FilterDefinitions.OfType<QueryBuilder>().SingleOrDefault(f => f.Name == filter) ?? throw new AuthorizationException();
        var definition = builder.Find(constraint) ?? throw new AuthorizationException();
        var rules = QueryBuilderData.TryGetValue(filter, out var existing) ? existing : QueryBuilderData[filter] = [];
        var groups = rules.Select(r => r.GetValueOrDefault("g", "0")).Distinct().Count();
        if (group < 0 || group > groups || group >= QueryBuilder.MaxGroups || rules.Count >= QueryBuilder.MaxRules) throw new LiveException("Too many query rules.");
        rules.Add(new() { ["g"] = group.ToString(), ["c"] = definition.Name, ["o"] = definition.Operators.Keys.First(), ["v"] = "", ["v2"] = "" });
        await SyncFilters();
    }
    public async Task RemoveQueryRule(string filter, int index)
    {
        if (!QueryBuilderData.TryGetValue(filter, out var rules) || index < 0 || index >= rules.Count) throw new LiveException("Invalid query rule.");
        rules.RemoveAt(index);
        // Renumber the groups so they stay 0..n-1.
        var order = rules.Select(r => r.GetValueOrDefault("g", "0")).Distinct().ToList();
        foreach (var rule in rules) rule["g"] = order.IndexOf(rule.GetValueOrDefault("g", "0")).ToString();
        await SyncFilters();
    }

    public async Task ResetToggledColumns()
    {
        var (_, table) = await ListTable();
        ToggledColumns = table.ColumnDefinitions.Where(c => c.IsToggleable && !c.IsToggledHiddenByDefault).Select(c => c.Name).ToList();
    }

    /// <summary>Saves an inline-editable cell (select, toggle, checkbox or text input column).</summary>
    public async Task UpdateColumnState(string record, string column, string value)
    {
        if (record is null || column is null || value is null) throw new LiveException("Invalid column state.");
        var (resource, _) = await ListTable();
        ResetErrors("tableColumns");
        var error = await resource.UpdateColumnState(record, column, value);
        if (error is not null)
        {
            AddError("tableColumns", error);
            Notifications.Notification.Make().Title(error).Danger().Send();
            return;
        }
        Notifications.Notification.Make().Title("Saved").Success().Send();
    }

    /// <summary>Runs an action of the empty state.</summary>
    public async Task RunEmptyStateAction(string name)
    {
        var (options, resource, _, _) = await runtime.Resolve(PanelId, PageKey);
        _ = await ListTable();
        if (await resource.RunEmptyStateAction(name) == "create")
            Redirect((Facade.Resolve<IHttpContextAccessor>().HttpContext?.Request.PathBase.Value ?? "") + options.ResourceUrl(resource, "create"));
    }
}
