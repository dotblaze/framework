using System.Linq.Expressions;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Grouping;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources;

// The list page table: querying (or custom records), groups, summaries, inline editing and per-record action authorization.
public abstract partial class Resource<T>
{
    public sealed override ITable TableDefinition => Definition;

    internal sealed override Task<ResourcePage> List(string search, string sort, bool descending, int page, IReadOnlyDictionary<string, string> filters)
    {
        var extras = TableRequest.Current();
        return ListTable(new TableState
        {
            Search = search, Sort = sort, Descending = descending, Page = page, Filters = filters,
            PerPage = extras.PerPage ?? "", Group = extras.Group ?? "", GroupDescending = extras.GroupDescending,
            ColumnSearches = extras.ColumnSearches?.Where(s => s.Value.Length > 0).ToDictionary() ?? new Dictionary<string, string>()
        });
    }

    internal async Task<ResourcePage> ListTable(TableState state)
    {
        var perPage = Definition.PerPage(state);
        var group = Definition.ActiveGroup(state);
        IReadOnlyList<T> items;
        int total;
        Query<T>? query = null;
        IReadOnlyList<T>? all = null;
        if (Definition.RecordSource is not null)
        {
            all = Definition.ApplyToRecords(state);
            total = all.Count;
            items = perPage == 0 ? all : all.Skip((state.Page - 1) * perPage).Take(perPage).ToArray();
        }
        else
        {
            query = Definition.Apply(Search(ScopedQuery(), state.Search.Trim()), state with { Search = state.Search.Trim() }, KeyName);
            var ordered = Definition.IsOrdered(state);
            var paged = Tables.Table<T>.Order(query, KeyName, !ordered, then: ordered);
            if (perPage == 0) { items = (await paged.Take(10000).Get()).ToList(); total = items.Count; }
            else
            {
                var results = await paged.Paginate(perPage, state.Page);
                items = results.Items.ToList(); total = results.Total;
            }
        }
        var rows = new List<ResourceRow>();
        foreach (var record in items)
        {
            var actions = new List<PanelAction>();
            foreach (var action in Definition.RecordActionDefinitions)
                if (await Allowed(action, record)) actions.Add(action);
            rows.Add(new(Id(record), Columns.Select(c => c.Display(record)).ToArray(), actions) { Record = record });
        }
        var lastPage = perPage == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)perPage));
        var page = new ResourcePage(rows, total, state.Page, lastPage);

        // Summaries: the current page (in memory) and all filtered records (in the database, or in memory for custom data).
        var summarized = Columns.Where(c => c.Summarizers.Count > 0).ToArray();
        var pageSummaries = new Dictionary<string, IReadOnlyList<SummaryValue>>();
        var allSummaries = new Dictionary<string, IReadOnlyList<SummaryValue>>();
        foreach (var column in summarized)
        {
            pageSummaries[column.Name] = Summaries(column, items);
            allSummaries[column.Name] = all is not null ? Summaries(column, all) : await Summaries(column, query!);
        }
        var groups = new List<TableGroupRows>();
        if (group is not null)
            for (var i = 0; i < items.Count;)
            {
                var key = group.KeyText(items[i]);
                var count = 1;
                while (i + count < items.Count && group.KeyText(items[i + count]) == key) count++;
                var summaries = new Dictionary<string, IReadOnlyList<SummaryValue>>();
                foreach (var column in summarized)
                    summaries[column.Name] = all is not null
                        ? Summaries(column, all.Where(r => group.KeyText(r) == key).ToArray())
                        : await Summaries(column, GroupQuery(query!, group, items[i]));
                groups.Add(new(i, count, key, group.Title(items[i]), group.Description(items[i]), summaries));
                i += count;
            }
        TableDetails.Attach(page, new TableDetails { State = state, PerPage = perPage, Group = group, Groups = groups, PageSummaries = pageSummaries, AllSummaries = allSummaries });
        return page;
    }

    static IReadOnlyList<SummaryValue> Summaries(Column column, IReadOnlyList<T> records)
    {
        var states = records.Select(r => column.State(r)).ToArray();
        return column.Summarizers.Select(s => new SummaryValue(s.DisplayLabel, s.Format(s.Summarize(states), column))).ToArray();
    }
    static async Task<IReadOnlyList<SummaryValue>> Summaries(Column column, Query<T> query)
    {
        var values = new List<SummaryValue>();
        foreach (var summarizer in column.Summarizers)
        {
            // Computed columns cannot be summarized in SQL: load their states (bounded) instead.
            var value = column.IsQueryable
                ? await summarizer.Summarize(query.AsQueryable(), column.Name)
                : summarizer.Summarize((await query.Take(10000).Get()).Select(r => column.State(r)).ToArray());
            values.Add(new(summarizer.DisplayLabel, summarizer.Format(value, column)));
        }
        return values;
    }
    static Query<T> GroupQuery(Query<T> query, Group group, T record)
    {
        var value = PropertyPath.Read(record, group.Attribute);
        if (!group.IsDate || value is not DateTime date) return PropertyPath.WhereEquals(query, group.Attribute, value);
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = PropertyPath.Access(parameter, group.Attribute);
        var from = Expression.Convert(Expression.Constant(date.Date), member.Type);
        var until = Expression.Convert(Expression.Constant(date.Date.AddDays(1)), member.Type);
        return query.Where(Expression.Lambda<Func<T, bool>>(Expression.AndAlso(Expression.GreaterThanOrEqual(member, from), Expression.LessThan(member, until)), parameter));
    }

    Task<bool> Allowed(PanelAction action, T record) => action.Kind switch
    {
        "view" => CanViewRecord(record), "edit" => CanEdit(record), "delete" => CanDelete(record),
        "custom" => action.Authorization(record), _ => Task.FromResult(false)
    };

    /// <summary>
    /// Saves an inline-edited cell: the column must be a declared, visible, enabled editable column and the user must be
    /// allowed to edit the record; the value must pass the column's rules. Returns an error message, or null when saved.
    /// </summary>
    internal sealed override async Task<string?> UpdateColumnState(string id, string columnName, string value)
    {
        if (Definition.RecordSource is not null) throw new AuthorizationException();
        var column = Definition.ColumnDefinitions.OfType<EditableColumn>().SingleOrDefault(c => c.Name == columnName && !c.IsHidden) ?? throw new AuthorizationException();
        var record = await Find(id);
        if (!await CanEdit(record) || column.IsDisabledFor(record)) throw new AuthorizationException();
        value = column.Normalize(value ?? "");
        if (column.Validate(value) is { } error) return error;
        object? state;
        if (column.UpdateStateCallback is null)
        {
            var path = PropertyPath.Resolve(typeof(T), column.Name);
            if (path.Length != 1 || path[0].SetMethod?.IsPublic != true) throw new InvalidOperationException($"Editable column '{column.Name}' needs a writable model property, or UpdateStateUsing().");
            try { state = PropertyPath.Convert(value, path[0].PropertyType); }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentException) { return "The value is invalid."; }
            if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, state);
            path[0].SetValue(record, state);
            await record.Save();
        }
        else
        {
            state = value;
            if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, state);
            await column.UpdateStateCallback(record, state);
        }
        if (column.AfterStateUpdatedCallback is not null) await column.AfterStateUpdatedCallback(record, state);
        return null;
    }

    /// <summary>Runs an empty state action; returns the URL to go to (create actions), or null.</summary>
    internal sealed override async Task<string?> RunEmptyStateAction(string name)
    {
        var action = Definition.EmptyStateActionDefinitions.SingleOrDefault(a => a.Name == name) ?? throw new AuthorizationException();
        if (action.Kind == "create") return await CanCreate() ? "create" : throw new AuthorizationException();
        if (action.Kind != "custom" || action.Handler is null) throw new AuthorizationException();
        if (!(action.HasAuthorization ? await action.Authorization(null) : await CanCreate())) throw new AuthorizationException();
        await DB.Connection(Connection).Transaction(() => action.Handler(null, new Dictionary<string, string>()));
        return null;
    }
}
