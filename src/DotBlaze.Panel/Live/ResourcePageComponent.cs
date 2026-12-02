using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Live;

[LiveName("panel::resource-page")]
public sealed class ResourcePageComponent(PanelRuntime runtime) : PanelFormComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string PageKey { get; set; } = "";
    [Locked] public string? RecordId { get; set; }
    [Locked] public string? TenantKey { get; set; }
    [Locked] public List<string> Transfers { get; set; } = [];
    public string Search { get; set; } = "";
    public string Sort { get; set; } = "";
    public bool Descending { get; set; }
    public int PageNumber { get; set; } = 1;
    public Dictionary<string, string> FilterValues { get; set; } = [];
    public List<string> SelectedRecords { get; set; } = [];
    [Locked] public string? ActionName { get; set; }
    [Locked] public string? ActionRecord { get; set; }
    [Locked] public List<string> ActionSelection { get; set; } = [];
    public Dictionary<string, object?> ActionData { get; set; } = [];
    public LiveFile? ImportFile { get; set; }
    [Locked] public List<string> ImportHeaders { get; set; } = [];
    [Locked] public int ImportRowCount { get; set; }
    public Dictionary<string, string> ColumnMapping { get; set; } = [];
    public List<string> ExportColumnNames { get; set; } = [];
    public string ExportFormat { get; set; } = "csv";
    public IReadOnlyList<Actions.Imports.ImportColumn> ImportColumnDefinitions { get; private set; } = [];
    public IReadOnlyList<Actions.Exports.ExportColumn> ExportColumnDefinitions { get; private set; } = [];
    public PanelView Model { get; private set; } = null!;
    public PanelAction? MountedAction { get; private set; }
    public string? Status { get; private set; }
    public override string View => "/Views/Panel/Live.cshtml";

    public override async Task Mount()
    {
        await runtime.Initialize(PanelId, TenantKey);
        Model = await runtime.Build(PanelId, PageKey, RecordId, Search, Sort, Descending, PageNumber, FilterValues);
        if (Model.Form is { } form) Fill(form, Model.Resource!);
        if (Model.Mode == "list") Transfers = await TransferJob.ForCurrentUser(PanelId, PageKey, TenantKey);
        foreach (var filter in Model.Resource!.Filters) FilterValues.TryAdd(filter.Name, "");
    }
    public override async Task Hydrate() { await runtime.Initialize(PanelId, TenantKey); await runtime.Resolve(PanelId, PageKey); }
    protected override async Task<Resource> FormResource()
    {
        var (_, resource, route, _) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation is not ("create" or "edit")) throw new AuthorizationException();
        if (route.Operation == "create") { if (!await resource.CanCreate()) throw new AuthorizationException(); }
        else await resource.Edit(RecordId!);
        return resource;
    }
    public override Task Updating(string property, object? value)
    {
        base.Updating(property, value);
        if (value is null && property != nameof(ImportFile)) throw new LiveException("Panel state cannot be null.");
        if (value is Dictionary<string, object?> data) _ = Strings(data);
        if (value is Dictionary<string, string> filters && filters.Values.Any(v => v is null)) throw new LiveException("Filter values must be strings.");
        if (value is List<string> selection && selection.Any(string.IsNullOrWhiteSpace)) throw new LiveException("Invalid record selection.");
        return Task.CompletedTask;
    }
    public override async Task Rendering()
    {
        Search ??= "";
        Sort ??= "";
        FilterValues ??= [];
        try { Model ??= await runtime.Build(PanelId, PageKey, RecordId, Search, Sort, Descending, PageNumber, FilterValues); }
        catch (ArgumentException e) { throw new LiveException(e.Message); }
        Model.LiveComponent = this;
        if (Model.Form is not null) Model.Form = new(RecordId, Values(), Errors.ToDictionary(e => e.Key.StartsWith("data.", StringComparison.OrdinalIgnoreCase) ? e.Key[5..] : e.Key, e => e.Value[0], StringComparer.OrdinalIgnoreCase));
        if (ActionName is not null)
        {
            MountedAction = await AuthorizedAction(ActionName, ActionRecord);
            if (MountedAction is Actions.ImportAction import) ImportColumnDefinitions = Model.Resource!.ImportColumns(import);
            if (MountedAction is Actions.ExportAction export) ExportColumnDefinitions = Model.Resource!.ExportColumns(export);
        }
    }
    public override async Task Updated(string property)
    {
        if (property is nameof(Search) or nameof(Sort) or nameof(Descending) || property.StartsWith(nameof(FilterValues))) { PageNumber = 1; SelectedRecords.Clear(); }
        if (!property.StartsWith("Data.", StringComparison.Ordinal)) return;
        var (_, resource, route, _) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation is not ("create" or "edit")) throw new AuthorizationException();
        var name = property[5..];
        var field = resource.Fields.SingleOrDefault(f => f.Name == name);
        if (field is null || field.IsDisabled) throw new AuthorizationException();
        var state = Strings(Data);
        field.AfterUpdate?.Invoke(state, state.GetValueOrDefault(name, ""));
        Data = ToState(state, resource.Fields);
        ResetErrors("Data." + name);
        if (field.Validate(state.GetValueOrDefault(name, ""), state) is { } error) AddError("Data." + name, error);
    }
    public async Task Save()
    {
        var (options, resource, route, page) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation is not ("create" or "edit")) throw new AuthorizationException();
        var form = await resource.Save(route.Operation == "create" ? null : RecordId, FormInput(), page, Uploads, MultipleUploads);
        ResetErrors();
        if (form.Errors.Count > 0)
        {
            foreach (var (name, error) in form.Errors) AddError("Data." + name, error);
            return;
        }
        Flash("panel.status", route.Operation == "create" ? "Record created." : "Record updated.");
        Redirect(Local(options.ResourceUrl(resource)));
    }
    public void ApplySearch() { PageNumber = 1; SelectedRecords.Clear(); }
    public void SortBy(string column) { Descending = Sort == column && !Descending; Sort = column; PageNumber = 1; SelectedRecords.Clear(); }
    public void GoToPage(int page) { PageNumber = page; SelectedRecords.Clear(); }
    public async Task MountAction(string name, string? record = null)
    {
        if (name == "delete-selected" && SelectedRecords is null) throw new LiveException("Invalid selection.");
        MountedAction = await AuthorizedAction(name, record);
        ActionName = name; ActionRecord = record;
        ActionSelection = name == "delete-selected" ? SelectedRecords.Distinct().ToList() : [];
        ActionData = ToState(MountedAction.FormSchema.Flatten().OfType<Field>().ToDictionary(f => f.Name, f => f.DefaultValue), MountedAction.FormSchema.Flatten().OfType<Field>());
        if (MountedAction is Actions.ExportAction export)
        {
            var (_, resource, _, _) = await runtime.Resolve(PanelId, PageKey);
            ExportColumnNames = resource.ExportColumns(export).Select(c => c.Name).ToList(); ExportFormat = "csv";
        }
        ImportFile = null; ImportHeaders.Clear(); ColumnMapping.Clear(); ImportRowCount = 0;
        ResetErrors();
        if (!MountedAction.ConfirmationRequired && MountedAction.FormSchema.Items.Count == 0) await ConfirmAction();
    }
    async Task<PanelAction> AuthorizedAction(string name, string? record)
    {
        var (_, resource, route, page) = await runtime.Resolve(PanelId, PageKey);
        if (route.Operation is not ("list" or "edit" or "view" or "delete")) throw new AuthorizationException();
        if (name is "import" or "export")
        {
            if (route.Operation != "list") throw new AuthorizationException();
            var action = resource.ToolbarActions.Concat(page?.GetHeaderActions() ?? []).SingleOrDefault(a => a.Name == name && a.Kind == name) ?? throw new AuthorizationException();
            if (action.HasAuthorization && !await action.Authorization(null)) throw new AuthorizationException();
            if (name == "import" && !await resource.CanCreate()) throw new AuthorizationException();
            return action;
        }
        if (name == "delete-selected")
            return resource.ToolbarActions.SingleOrDefault(a => a.Kind == "delete-bulk") ?? throw new AuthorizationException();
        if (record is null) throw new AuthorizationException();
        if (name == "delete") { await resource.ConfirmDelete(record); return Actions.DeleteAction.Make(); }
        return await resource.ResolveAction(name, record);
    }
    public async Task ConfirmAction()
    {
        if (ActionName is null) throw new AuthorizationException();
        var action = await AuthorizedAction(ActionName, ActionRecord);
        var (options, resource, _, _) = await runtime.Resolve(PanelId, PageKey);
        ResetErrors();
        if (action is Actions.ImportAction import)
        {
            try
            {
                var csv = ReadImport(import);
                if (import.IsQueued) { await QueueTransfer(import, csv, Actions.Exports.ExportFormat.Csv); CancelAction(); return; }
                var result = await resource.Import(import, csv, ColumnMapping);
                Status = $"Imported {result.SuccessfulRows} rows; {result.Failures.Count} failed.";
                if (result.Failures.Count > 0)
                {
                    var report = Actions.TabularFile.Write("failed-import", ["Row", .. csv.Headers, "Import error"],
                        result.Failures.Select(f => (IReadOnlyList<string>)new[] { f.Row.ToString() }.Concat(csv.Headers.Select(h => f.Data[h])).Append(f.Error).ToArray()), Actions.Exports.ExportFormat.Csv);
                    Download(report.Content, report.Name, report.ContentType);
                }
                CancelAction(); return;
            }
            catch (Exception e) when (e is FormatException or ArgumentException) { AddError("action", e.Message); return; }
        }
        else if (action is Actions.ExportAction export)
        {
            try
            {
                var format = ExportFormat switch { "csv" => Actions.Exports.ExportFormat.Csv, "xlsx" => Actions.Exports.ExportFormat.Xlsx, _ => throw new ArgumentException("Choose CSV or XLSX.") };
                if (export.IsQueued) { await QueueTransfer(export, null, format); CancelAction(); return; }
                var file = await resource.Export(export, ExportColumnNames, format, Search, Sort, Descending, FilterValues);
                Download(file.Content, file.Name, file.ContentType); CancelAction(); Status = "Export ready."; return;
            }
            catch (ArgumentException e) { AddError("action", e.Message); return; }
        }
        else if (action.Kind == "delete-bulk")
        {
            try { await resource.DeleteSelected(ActionSelection); }
            catch (ArgumentException e) { AddError("action", e.Message); return; }
        }
        else if (action.Kind == "delete") await resource.Delete(ActionRecord!);
        else
        {
            var data = Strings(ActionData);
            var declared = new Dictionary<string, string>();
            foreach (var field in action.FormSchema.Visible(data).OfType<Field>().Where(f => !f.IsDisabled))
            {
                var value = data.GetValueOrDefault(field.Name, "");
                if (field.Validate(value, data) is { } error) AddError("ActionData." + field.Name, error);
                declared[field.Name] = value;
            }
            if (HasErrors()) return;
            await resource.ExecuteAction(ActionName, ActionRecord!, declared);
        }
        Status = action.Kind is "delete" or "delete-bulk" ? "Record deleted." : "Action completed.";
        CancelAction(); SelectedRecords.Clear();
        if (RecordId is not null && action.Kind == "delete") { Flash("panel.status", Status); Redirect(Local(options.ResourceUrl(resource))); SkipRender(); }
    }
    async Task QueueTransfer(PanelAction action, Actions.CsvData? csv, Actions.Exports.ExportFormat format)
    {
        var id = Guid.NewGuid().ToString("N");
        await TransferJob.Write(id, ".request", new TransferRequest(Auth.Id()!.ToString()!, PanelId, PageKey, TenantKey, action.Name,
            csv, new(ColumnMapping), new(ExportColumnNames), format, Search, Sort, Descending, new(FilterValues)));
        var dispatch = new TransferJob { TransferId = id }.Dispatch();
        var queue = action is Actions.ImportAction import ? import.QueueName : ((Actions.ExportAction)action).QueueName;
        var connection = action is Actions.ImportAction input ? input.QueueConnection : ((Actions.ExportAction)action).QueueConnection;
        dispatch = dispatch.OnQueue(queue); if (connection is not null) dispatch = dispatch.OnConnection(connection);
        await dispatch;
        Transfers.Add(id); Status = "Transfer queued. Check its result below.";
    }
    public async Task CheckTransfer(string id)
    {
        if (!Transfers.Contains(id)) throw new AuthorizationException();
        var request = await TransferJob.Read<TransferRequest>(id, ".request");
        if (request.Panel != PanelId || request.Page != PageKey || request.Tenant != TenantKey) throw new AuthorizationException();
        await TransferJob.Authorize(request);
        if (!File.Exists(TransferJob.PathFor(id, ".result"))) { Status = "Transfer waiting or running. If the worker stopped, inspect its log before retrying."; return; }
        var result = await TransferJob.Read<TransferResult>(id, ".result");
        Status = result.Status;
        if (result.File is { } file) Download(file.Content, file.Name, file.ContentType);
    }
    public async Task PreviewImport()
    {
        if (ActionName is null || await AuthorizedAction(ActionName, ActionRecord) is not Actions.ImportAction action) throw new AuthorizationException();
        ResetErrors();
        try
        {
            var data = ReadImport(action);
            var (_, resource, _, _) = await runtime.Resolve(PanelId, PageKey);
            ImportHeaders = data.Headers.ToList(); ImportRowCount = data.Rows.Count;
            ColumnMapping = resource.ImportColumns(action).ToDictionary(c => c.Name, c => data.Headers.FirstOrDefault(h => string.Equals(h, c.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(h, c.LabelText, StringComparison.OrdinalIgnoreCase)) ?? "");
        }
        catch (Exception e) when (e is FormatException or ArgumentException) { AddError("action", e.Message); }
    }
    Actions.CsvData ReadImport(Actions.ImportAction action)
    {
        if (ImportFile is null) throw new ArgumentException("Upload a CSV file first.");
        if (ImportFile.Size > 5 * 1024 * 1024) throw new ArgumentException("Import files must be at most 5 MB.");
        using var stream = ImportFile.OpenRead();
        return Actions.TabularFile.ReadCsv(stream, action.MaximumRows);
    }
    public void CancelAction() { ActionName = null; ActionRecord = null; ActionSelection.Clear(); ActionData.Clear(); MountedAction = null; ImportFile = null; ImportHeaders.Clear(); ColumnMapping.Clear(); ResetErrors(); }

    static string Local(string path) => (Facade.Resolve<IHttpContextAccessor>().HttpContext?.Request.PathBase.Value ?? "") + path;
    internal static Dictionary<string, string> Strings(IReadOnlyDictionary<string, object?>? data) => data is null
        ? throw new LiveException("Form data must be an object.") : data.ToDictionary(p => p.Key, p => p.Value switch
    {
        null => "", string value => value, bool value => value ? "true" : "false",
        JsonElement { ValueKind: JsonValueKind.Null } => "",
        JsonElement { ValueKind: JsonValueKind.String } json => json.GetString()!,
        JsonElement { ValueKind: JsonValueKind.True } => "true",
        JsonElement { ValueKind: JsonValueKind.False } => "false",
        JsonElement { ValueKind: JsonValueKind.Number } json => json.GetRawText(),
        _ => throw new LiveException("Form fields must contain scalar values.")
    });
    static Dictionary<string, object?> ToState(IReadOnlyDictionary<string, string> values, IEnumerable<Field> fields)
    {
        var booleans = fields.Where(f => f.InputType == "checkbox").Select(f => f.Name).ToHashSet();
        return values.ToDictionary(p => p.Key, p => booleans.Contains(p.Key) ? (object?)(p.Value is "true" or "1" or "on") : p.Value);
    }
}
