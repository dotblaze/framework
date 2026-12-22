using DotBlaze.Actions;
using DotBlaze.Actions.Exports;
using DotBlaze.Forms.Components;
using DotBlaze.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources;

// Record, header and bulk actions: per-record authorization and execution (delete, force delete, restore, replicate, custom).
public abstract partial class Resource<T>
{
    /// <summary>Policy for ForceDeleteAction; defaults to the delete policy.</summary>
    protected virtual Task<bool> CanForceDelete(T record) => CanDelete(record);
    /// <summary>Policy for RestoreAction; defaults to the delete policy.</summary>
    protected virtual Task<bool> CanRestore(T record) => CanDelete(record);
    /// <summary>Policy for ReplicateAction; defaults to create and view.</summary>
    protected virtual async Task<bool> CanReplicate(T record) => await CanCreate() && await CanViewRecord(record);

    public sealed override bool SoftDeletes => typeof(ISoftDeletes).IsAssignableFrom(typeof(T));
    internal sealed override IReadOnlyList<PanelAction> RecordActionDefinitions => Definition.RecordActionDefinitions;
    static bool Trashed(T? record) => record is ISoftDeletes { DeletedAt: not null };
    static bool FindsTrashed(PanelAction action) => action.Kind is "restore" or "force-delete" or "restore-bulk" or "force-delete-bulk" or "delete-bulk";

    async Task<T> FindFor(PanelAction action, string id)
    {
        if (!SoftDeletes || !FindsTrashed(action)) return await Find(id);
        return await FindRecord(ScopedQuery().WithTrashed(), id);
    }

    /// <summary>The per-record (or record-less) rule for an action: kind, record state, policy, visibility and the action's own Authorize.</summary>
    internal async Task<bool> ActionAllowed(PanelAction action, T? record)
    {
        if (action.Kind == "group" || !action.IsVisibleFor(record)) return false;
        var trashed = Trashed(record);
        var allowed = (action.Kind, record) switch
        {
            ("bulk", null) => await CanView(),
            ("custom" or "bulk", _) => action.HasAuthorization ? await action.Authorization(record) : action.UrlResolver is not null,
            ("create" or "import", _) => await CanCreate(),
            ("export", _) => await CanView(),
            ("delete-bulk" or "force-delete-bulk" or "restore-bulk" or "export-bulk", null) => await CanView(),
            (_, null) => false,
            ("view", _) or ("export-bulk", _) => !trashed && await CanViewRecord(record),
            ("edit", _) => !trashed && await CanEdit(record),
            ("delete" or "delete-bulk", _) => !trashed && await CanDelete(record),
            ("replicate", _) => !trashed && await CanReplicate(record),
            ("force-delete" or "force-delete-bulk", _) => (trashed || !SoftDeletes) && await CanForceDelete(record),
            ("restore" or "restore-bulk", _) => trashed && await CanRestore(record),
            _ => false
        };
        if (!allowed) return false;
        // On prebuilt actions, Authorize narrows the policy; bulk actions check it per record.
        if (action.Kind is "custom" or "bulk" || !action.HasAuthorization || action.IsBulk && record is null) return true;
        return await action.Authorization(record);
    }

    internal sealed override async Task<IReadOnlyList<PanelAction>> AllowedActions(IEnumerable<PanelAction> actions, object? record)
    {
        var typed = record as T;
        if (record is not null && typed is null) throw new InvalidOperationException("The record does not belong to this resource.");
        var result = new List<PanelAction>();
        foreach (var action in actions)
        {
            if (action is ActionGroup group)
            {
                var children = new List<PanelAction>();
                foreach (var child in group.Actions) if (await ActionAllowed(child, typed)) children.Add(child);
                if (children.Count > 0 && group.IsVisibleFor(record)) result.Add(group.WithActions(children));
            }
            else if (await ActionAllowed(action, typed)) result.Add(action);
        }
        return result;
    }

    internal sealed override async Task<IReadOnlyList<PanelAction>> AllowedActionsFor(IEnumerable<PanelAction> actions, string? id)
    {
        if (id is null) return await AllowedActions(actions, null);
        var list = actions.ToList();
        var record = await Find(id);
        return await AllowedActions(list, record);
    }

    internal sealed override async Task<bool> CanRunAction(PanelAction action, string? id) =>
        await ActionAllowed(action, id is null ? null : await FindFor(action, id));

    internal sealed override async Task<ResourceForm> RecordForm(string id, bool write)
    {
        if (write) return await Edit(id);
        var record = await Find(id);
        if (!await CanViewRecord(record)) throw new AuthorizationException();
        return await ReadForm(record, id);
    }

    internal sealed override async Task<object?> ActionRecord(PanelAction action, string id)
    {
        var record = await FindFor(action, id);
        return await ActionAllowed(action, record) ? record : null;
    }

    internal sealed override async Task<ActionOutcome> RunAction(PanelAction action, string? id, IReadOnlyDictionary<string, string> data)
    {
        var record = id is null ? null : await FindFor(action, id);
        if (!await ActionAllowed(action, record)) throw new AuthorizationException();
        string? redirectId = null, redirectUrl = null;
        await DB.Connection(Connection).Transaction(async () =>
        {
            switch (action.Kind)
            {
                case "delete": await record!.Delete(); break;
                case "force-delete": await record!.ForceDelete(); break;
                case "restore": await record!.Restore(); break;
                case "replicate":
                    var replicate = (ReplicateAction)action;
                    var replica = record!.Replicate(replicate.ExcludedAttributes.ToArray());
                    if (replicate.BeforeSaving is { } before) await before(replica, data);
                    else Fill(replica, action, data);
                    if (TenantOwnership() is { } ownership) ownership.Property.SetValue(replica, ownership.Value);
                    AssignParent(replica);
                    await replica.Save();
                    await AttachToParent(replica);
                    if (replicate.AfterSaving is { } after) await after(replica, record);
                    redirectId = Id(replica);
                    if (action.SuccessRedirectResolver is { } resolve) { redirectUrl = resolve(replica); redirectId = null; }
                    break;
                case "custom":
                    if (action.Handler is null) throw new InvalidOperationException($"The action {action.Name} requires a handler: .Action(record => ...).");
                    await action.Handler(record, data);
                    break;
                default: throw new AuthorizationException();
            }
        });
        var url = redirectUrl ?? (action.Kind != "replicate" ? action.SuccessRedirectResolver?.Invoke(record) : null);
        var toReplica = redirectId is not null && action is ReplicateAction { RedirectsToReplica: true };
        return new(action.DefaultSuccessTitle, url, toReplica ? "edit" : null, toReplica ? redirectId : null);
    }

    void Fill(T replica, PanelAction action, IReadOnlyDictionary<string, string> data)
    {
        foreach (var field in action.FormSchema.Visible(data).OfType<Field>().Where(f => !f.IsDisabled && data.ContainsKey(f.Name)))
        {
            var properties = PropertyPath.Resolve(typeof(T), field.Name);
            if (properties.Length != 1 || properties[0].SetMethod?.IsPublic != true) continue;
            properties[0].SetValue(replica, field.ConvertValue(data[field.Name], properties[0].PropertyType));
        }
    }

    internal sealed override async Task<ActionOutcome> RunBulkAction(PanelAction action, IReadOnlyList<string> ids, IReadOnlyDictionary<string, string> data)
    {
        if (!action.IsBulk || !await ActionAllowed(action, null)) throw new AuthorizationException();
        var records = await SelectedRecords(action, ids);
        await DB.Connection(Connection).Transaction(async () =>
        {
            foreach (var record in records)
                switch (action.Kind)
                {
                    case "delete-bulk": await record.Delete(); break;
                    case "force-delete-bulk": await record.ForceDelete(); break;
                    case "restore-bulk": await record.Restore(); break;
                    case "bulk": break;
                    default: throw new AuthorizationException();
                }
            if (action.Kind == "bulk")
            {
                if (action.BulkHandler is null) throw new InvalidOperationException($"The bulk action {action.Name} requires a handler: .Action(records => ...).");
                await action.BulkHandler(records.Cast<object>().ToList(), data);
            }
        });
        return new(action.DefaultSuccessTitle, action.SuccessRedirectResolver?.Invoke(null));
    }

    /// <summary>
    /// The selected records, found in the resource's scoped query (so foreign ids are not found), each authorized.
    /// Records the action does not apply to (restoring a record that is not trashed) are skipped.
    /// </summary>
    async Task<List<T>> SelectedRecords(PanelAction action, IReadOnlyList<string> ids)
    {
        if (ids.Count is < 1 or > 100 || ids.Distinct().Count() != ids.Count) throw new ArgumentException("Select between 1 and 100 distinct records.");
        var records = new List<T>();
        foreach (var id in ids)
        {
            var record = await FindFor(action, id);
            var trashed = Trashed(record);
            if (action.Kind == "restore-bulk" && !trashed || action.Kind == "delete-bulk" && trashed || action.Kind == "force-delete-bulk" && SoftDeletes && !trashed) continue;
            if (!await ActionAllowed(action, record)) throw new AuthorizationException();
            records.Add(record);
        }
        if (records.Count == 0) throw new ArgumentException("None of the selected records can be changed by this action.");
        return records;
    }

    internal sealed override IReadOnlyList<ExportColumn> ExportColumns(Type? exporter) => Transfer<Exporter<T>>(exporter).GetColumns();

    internal sealed override async Task<ExportFile> ExportSelected(ExportBulkAction action, IReadOnlyList<string> ids, IReadOnlyList<string> names, ExportFormat format)
    {
        if (!await ActionAllowed(action, null)) throw new AuthorizationException();
        var definitions = ExportColumns(action.ExporterType);
        if (names.Count == 0 || names.Distinct().Count() != names.Count || names.Any(n => !definitions.Any(c => c.Name == n))) throw new ArgumentException("Select available export columns.");
        var columns = names.Select(n => definitions.Single(c => c.Name == n)).ToArray();
        var records = await SelectedRecords(action, ids);
        var file = TabularFile.Write(Slug, columns.Select(c => c.LabelText).ToArray(), records.Select(r => (IReadOnlyList<string>)columns.Select(c => c.Value(r)).ToArray()), format);
        if (file.Content.Length > 10 * 1024 * 1024) throw new ArgumentException("Export exceeds 10 MB; select fewer records.");
        return file;
    }

    // Compatibility with the original action API.
    internal sealed override async Task<ResourceForm> ConfirmDelete(string id, IEnumerable<PanelAction> actions) =>
        await ReadForm(await FindFor("delete", id, actions), id);
    internal sealed override async Task Delete(string id, IEnumerable<PanelAction> actions) =>
        await (await FindFor("delete", id, actions)).Delete();
    internal sealed override async Task<bool> OffersRecordAction(string kind, string id) =>
        await Offers(kind, await Find(id), RecordActionDefinitions);

    async Task<T> FindFor(string kind, string id, IEnumerable<PanelAction> actions)
    {
        var record = await Find(id);
        return await Offers(kind, record, actions) ? record : throw new AuthorizationException();
    }
    // An action in a hidden group is hidden too.
    async Task<bool> Offers(string kind, T record, IEnumerable<PanelAction> actions)
    {
        foreach (var action in actions.Where(a => a is not ActionGroup || a.IsVisibleFor(record)).SelectMany(a => a.Flatten()).Where(a => a.Kind == kind))
            if (await ActionAllowed(action, record)) return true;
        return false;
    }
    internal sealed override async Task DeleteSelected(IReadOnlyList<string> ids)
    {
        var action = ToolbarActions.SelectMany(a => a.Flatten()).FirstOrDefault(a => a.Kind == "delete-bulk") ?? throw new AuthorizationException();
        await RunBulkAction(action, ids, new Dictionary<string, string>());
    }
    internal sealed override async Task<PanelAction> ResolveAction(string name, string id)
    {
        var action = Definition.RecordActionDefinitions.SelectMany(a => a.Flatten()).SingleOrDefault(a => a.Name == name && a.Kind == "custom") ?? throw new AuthorizationException();
        if (!await ActionAllowed(action, await Find(id))) throw new AuthorizationException();
        return action;
    }
    internal sealed override async Task ExecuteAction(string name, string id, IReadOnlyDictionary<string, string> data) =>
        await RunAction(await ResolveAction(name, id), id, data);
}
