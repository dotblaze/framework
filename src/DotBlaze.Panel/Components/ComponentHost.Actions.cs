using System.Text.Json;
using DotBlaze.Forms.Components;
using ComponentAction = DotBlaze.Actions.Action;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    internal async Task<(ComponentAction Action, object? Record)> ResolveAction(string name, string? tableName, string? recordId)
    {
        ComponentAction? action;
        object? record = null;
        if (tableName is not null)
        {
            var table = Tables.GetValueOrDefault(tableName) ?? throw new AuthorizationException();
            action = table.Settings.RecordActionDefinitions.Concat(table.Settings.ToolbarActionDefinitions).SelectMany(a => a.Flatten()).SingleOrDefault(a => a.Name == name);
            if (recordId is not null) record = await table.Find(recordId);
        }
        else action = Actions.GetValueOrDefault(name);
        if (action is null || !action.IsVisibleFor(record) || !await action.Authorization(record)) throw new AuthorizationException();
        if (action.UrlResolver is null && action.Handler is null && action.BulkHandler is null)
            throw new InvalidOperationException($"Standalone action '{name}' needs an explicit handler. Resource CRUD is not implicit.");
        return (action, record);
    }

    internal async Task<bool> Dispatch(string method, IReadOnlyList<JsonElement> args)
    {
        if (!method.StartsWith("$components_", StringComparison.Ordinal)) return false;
        string Arg(int i) => i < args.Count && args[i].ValueKind == JsonValueKind.String ? args[i].GetString()! : throw new LiveException("Invalid component action arguments.");
        string? Optional(int i) => i >= args.Count || args[i].ValueKind == JsonValueKind.Null ? null : Arg(i);
        switch (method)
        {
            case "$components_mount":
            {
                var name = Arg(0); var table = Optional(1); var id = Optional(2);
                var (action, record) = await ResolveAction(name, table, id);
                if (action.UrlResolver is not null || action is DotBlaze.Actions.ActionGroup) throw new AuthorizationException();
                State.Action = name; State.ActionTable = table; State.ActionRecord = id;
                await BindMountedAction();
                await Fill(ActionForm, action.FormFiller?.Invoke(record));
                if (!action.HasModal) await ExecuteAction();
                break;
            }
            case "$components_loadwidget":
                var widgetName = Arg(0);
                if (!Widgets.TryGetValue(widgetName, out var widget) || !await widget.CanView()) throw new AuthorizationException();
                if (!State.LoadedWidgets.Contains(widgetName)) State.LoadedWidgets.Add(widgetName);
                break;
            case "$components_wizard":
                if (args.Count != 3 || !args[2].TryGetInt32(out var step)) throw new LiveException("Invalid wizard step.");
                await ValidateWizard(Arg(0), Arg(1), step); break;
            case "$components_confirm": await ExecuteAction(); break;
            case "$components_cancel": Cancel(); break;
            case "$components_items":
                if (args.Count < 4 || !args[2].TryGetInt32(out var itemIndex) || !args[3].TryGetInt32(out var itemPosition)) throw new LiveException("Invalid item arguments.");
                ModifyItems(Arg(0), Arg(1), itemIndex, itemPosition, Optional(4)); break;
            case "$components_RemoveUpload":
            case "$components_ReorderUpload":
            {
                var form = Arg(0); var name = Arg(1);
                if (!Forms.TryGetValue(form, out var definition)) throw new AuthorizationException();
                var values = State.Forms[form];
                var field = definition.Schema.Visible(values).OfType<FileUpload>().SingleOrDefault(f => f.Name == name && !f.IsDisabled) ?? throw new AuthorizationException();
                var paths = field.Paths(values.GetValueOrDefault(name, field.DefaultValue));
                var index = args.Count > 2 && args[2].TryGetInt32(out var n) ? n : -1;
                if (method == "$components_ReorderUpload")
                {
                    if (!field.IsMultiple || !field.IsReorderable || index < 0 || index >= paths.Count || args.Count != 4 || !args[3].TryGetInt32(out var to) || to < 0 || to >= paths.Count) throw new LiveException("Invalid file index.");
                    var path = paths[index]; paths.RemoveAt(index); paths.Insert(to, path);
                }
                else if (!field.IsDeletable) throw new AuthorizationException();
                else if (index >= 0) { if (index >= paths.Count) throw new LiveException("Invalid file index."); paths.RemoveAt(index); }
                else { paths.Clear(); State.Uploads[form].Remove(name); State.MultipleUploads[form].Remove(name); }
                values[name] = field.IsMultiple ? JsonSerializer.Serialize(paths) : paths.FirstOrDefault() ?? "";
                break;
            }
            case "$components_applyfilters":
            case "$components_resetfilters":
            case "$components_AddQueryRule":
            case "$components_RemoveQueryRule": FilterAction(method, args); break;
            case "$components_cell":
            {
                var name = Arg(0); var id = Arg(1); var column = Arg(2); var value = Arg(3);
                if (!Tables.TryGetValue(name, out var table)) throw new AuthorizationException();
                var errorKey = "Components.Tables." + name + ".cell";
                Owner.ResetErrors(errorKey);
                if (await table.Update(id, column, value) is { } error) { Owner.AddError(errorKey, error); throw new LiveValidationException(); }
                break;
            }
            case "$components_page":
            {
                var name = Arg(0);
                if (!Tables.TryGetValue(name, out var table) || args.Count != 2 || !args[1].TryGetInt32(out var page)) throw new LiveException("Invalid page.");
                var state = State.Tables[name]; var result = await table.Read(state);
                state.Page = Math.Clamp(page, 1, result.LastPage); state.Selected.Clear(); break;
            }
            case "$components_sort":
            {
                var name = Arg(0); var column = Arg(1);
                if (!Tables.TryGetValue(name, out var table) || !table.Settings.ColumnDefinitions.Any(c => c.Name == column && c.IsSortable)) throw new LiveException("Unknown sortable column.");
                var state = State.Tables[name]; state.Descending = state.Sort == column && !state.Descending; state.Sort = column; state.Page = 1; state.Selected.Clear(); break;
            }
            default: throw new LiveException("Unknown component action.");
        }
        return true;
    }

    async Task ExecuteAction()
    {
        if (State.Action is not { } name) throw new LiveException("No mounted action.");
        var (action, record) = await ResolveAction(name, State.ActionTable, State.ActionRecord);
        await SaveForm(ActionForm, async data =>
        {
            if (action.IsBulk)
            {
                if (State.ActionTable is not { } tableName || action.BulkHandler is null) throw new AuthorizationException();
                var table = Tables[tableName];
                var records = new List<object>();
                foreach (var id in State.Tables[tableName].Selected.Distinct())
                {
                    var selected = await table.Find(id);
                    if (!await action.Authorization(selected)) throw new AuthorizationException();
                    records.Add(selected);
                }
                if (records.Count == 0) throw new LiveException("Select at least one record.");
                await action.BulkHandler(records, data);
                State.Tables[tableName].Selected.Clear();
            }
            else await (action.Handler ?? throw new InvalidOperationException("An action handler is required."))(record, data);
        });
        Cancel();
    }
    internal const string ActionForm = "mounted-action";
    async Task BindMountedAction()
    {
        if (State.Action is not { } name) return;
        var (action, record) = await ResolveAction(name, State.ActionTable, State.ActionRecord);
        Forms[ActionForm] = new(action.FormSchema, () => Task.FromResult(action.FormFiller?.Invoke(record) ?? (IReadOnlyDictionary<string, string>)new Dictionary<string, string>()), () => Task.FromResult(record));
    }
    void Cancel()
    {
        State.Action = State.ActionTable = State.ActionRecord = null;
        foreach (var key in Owner.Errors.Keys.Where(k => k.StartsWith(FormPath(ActionForm) + ".", StringComparison.OrdinalIgnoreCase)).ToArray()) Owner.ResetErrors(key);
        State.Forms.Remove(ActionForm); State.Original.Remove(ActionForm); State.Uploads.Remove(ActionForm); State.MultipleUploads.Remove(ActionForm);
        // Item state is indexed by parent path, including arbitrarily nested item collections.
        foreach (var key in State.Items.Keys.Where(k => k.Contains(ItemKey(FormPath(ActionForm) + "."), StringComparison.Ordinal)).ToArray()) State.Items.Remove(key);
        Forms.Remove(ActionForm);
    }
}
