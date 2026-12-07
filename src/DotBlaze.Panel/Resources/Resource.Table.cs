using System.Linq.Expressions;
using System.Reflection;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using Microsoft.AspNetCore.Http;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources;
using Schema = global::DotBlaze.Schemas.Schema;

// The list page table: querying, rows and per-record action authorization.
public abstract partial class Resource<T>
{
    internal sealed override async Task<ResourcePage> List(string search, string sort, bool descending, int page, IReadOnlyDictionary<string, string> filters)
    {
        var query = Definition.Apply(Search(ScopedQuery(), search), search, sort, descending, filters);
        var ordered = sort.Length > 0 || Definition.DefaultSortColumn.Length > 0;
        query = Tables.Table<T>.Order(query, KeyName, !ordered, then: ordered);
        var results = await query.Paginate(Definition.PageSize, page);
        var rows = new List<ResourceRow>();
        foreach (var record in results.Items)
        {
            var actions = new List<PanelAction>();
            foreach (var action in Definition.RecordActionDefinitions)
                if (await Allowed(action, record)) actions.Add(action);
            rows.Add(new(Id(record), Columns.Select(c => c.Display(record)).ToArray(), actions) { Record = record });
        }
        return new(rows, results.Total, page, Math.Max(1, results.LastPage));
    }
    Task<bool> Allowed(PanelAction action, T record) => action.Kind switch
    {
        "view" => CanViewRecord(record), "edit" => CanEdit(record), "delete" => CanDelete(record),
        "custom" => action.Authorization(record), _ => Task.FromResult(false)
    };
}
