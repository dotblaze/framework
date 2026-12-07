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

// Record actions: delete, bulk delete, custom actions.
public abstract partial class Resource<T>
{
    internal sealed override async Task<ResourceForm> ConfirmDelete(string id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        return await ReadForm(record, id);
    }
    internal sealed override async Task Delete(string id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        await record.Delete();
    }
    internal sealed override async Task DeleteSelected(IReadOnlyList<string> ids)
    {
        if (!ToolbarActions.Any(a => a.Kind == "delete-bulk")) throw new AuthorizationException();
        if (ids.Count is < 1 or > 100 || ids.Distinct().Count() != ids.Count) throw new ArgumentException("Select between 1 and 100 distinct records.");
        await DB.Connection(Connection).Transaction(async () =>
        {
            var records = new List<T>();
            foreach (var id in ids)
            {
                var record = await Find(id);
                if (!await CanDelete(record)) throw new AuthorizationException();
                records.Add(record);
            }
            foreach (var record in records) await record.Delete();
        });
    }
    internal sealed override async Task<PanelAction> ResolveAction(string name, string id)
    {
        var action = Definition.RecordActionDefinitions.SingleOrDefault(a => a.Name == name && a.Kind == "custom") ?? throw new AuthorizationException();
        if (!await Allowed(action, await Find(id))) throw new AuthorizationException();
        return action;
    }
    internal sealed override async Task ExecuteAction(string name, string id, IReadOnlyDictionary<string, string> data)
    {
        var action = await ResolveAction(name, id);
        if (action.Handler is null) throw new InvalidOperationException("An action requires a handler.");
        var record = await Find(id);
        if (!await action.Authorization(record)) throw new AuthorizationException();
        await DB.Connection(Connection).Transaction(() => action.Handler(record, data));
    }
}
