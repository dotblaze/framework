using System.Linq.Expressions;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Grouping;

namespace DotBlaze.Panel;

/// <summary>Shared query, grouping and summaries for Panel and standalone tables.</summary>
internal static class TableQuery<T> where T : Model<T>, new()
{
    internal static async Task<ResourcePage> Read(Table<T> definition, TableState state, Func<Query<T>> source, IReadOnlyList<string> keyNames,
        Func<T, string> recordKey, Func<T, Task<IReadOnlyList<DotBlaze.Actions.Action>>> allowed)
    {
        var perPage = definition.PerPage(state);
        var group = definition.ActiveGroup(state);
        IReadOnlyList<T> items;
        int total;
        Query<T>? query = null;
        IReadOnlyList<T>? all = null;
        if (definition.RecordSource is not null)
        {
            all = definition.ApplyToRecords(state);
            total = all.Count;
            items = perPage == 0 ? all : all.Skip((state.Page - 1) * perPage).Take(perPage).ToArray();
        }
        else
        {
            query = definition.ApplyWithKeys(source(), state with { Search = state.Search.Trim() }, keyNames);
            var ordered = definition.IsOrdered(state);
            var paged = query;
            for (var i = 0; i < keyNames.Count; i++)
                paged = Tables.Table<T>.Order(paged, keyNames[i], !ordered, then: ordered || i > 0);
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
            var actions = await allowed(record);
            rows.Add(new(recordKey(record), definition.ColumnDefinitions.Select(c => c.Display(record)).ToArray(), actions) { Record = record });
        }
        var lastPage = perPage == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)perPage));
        var page = new ResourcePage(rows, total, state.Page, lastPage);

        // Summaries: the current page (in memory) and all filtered records (in the database, or in memory for custom data).
        var summarized = definition.ColumnDefinitions.Where(c => c.Summarizers.Count > 0).ToArray();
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

}
