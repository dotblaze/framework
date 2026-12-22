using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Live;

// Action modals and their execution: record, header and bulk actions, prebuilt and custom, import/export transfers.
// Every call re-resolves the action by name from the page's own definitions (a whitelist) and re-authorizes it.
public sealed partial class ResourcePageComponent
{
    /// <summary>The kind of notification shown for Status: success or danger.</summary>
    public string StatusColor { get; private set; } = "success";
    /// <summary>Counts mounted actions, so a re-mounted modal (create another) is a new dialog.</summary>
    [Locked] public int ActionMounts { get; set; }

    public async Task MountAction(string name, string? record = null)
    {
        if (SelectedRecords is null) throw new LiveException("Invalid selection.");
        if (name.Length > 100 || record is { Length: > 200 }) throw new AuthorizationException();
        CancelAction();
        var (action, recordId) = await FindAction(name, record);
        var resource = (await runtime.Resolve(PanelId, PageKey)).Resource;
        if (action.IsBulk)
        {
            ActionSelection = SelectedRecords.Distinct().ToList();
            if (ActionSelection.Count == 0) { Status = "Select records first."; StatusColor = "danger"; return; }
        }
        MountedAction = action; ActionName = name; ActionRecord = recordId; ActionMounts++;
        var fields = FormFields(resource, action).ToArray();
        var values = fields.ToDictionary(f => f.Name, f => f.DefaultValue);
        if (action.Kind is "edit" && action.OpensInModal && recordId is not null) values = new((await resource.RecordForm(recordId, true)).Values);
        else if (action.Kind is "create" && action.OpensInModal) values = new((await resource.NewForm()).Values);
        else if (action.FormFiller is { } fill)
            foreach (var (key, value) in fill(recordId is null ? null : await resource.ActionRecord(action, recordId)))
                if (values.ContainsKey(key)) values[key] = value;
        ActionData = ToState(values, fields);
        if (action is Actions.ExportAction export) { ExportColumnNames = resource.ExportColumns(export).Select(c => c.Name).ToList(); ExportFormat = "csv"; }
        if (action is Actions.ExportBulkAction bulkExport) { ExportColumnNames = resource.ExportColumns(bulkExport.ExporterType).Select(c => c.Name).ToList(); ExportFormat = "csv"; }
        ResetErrors();
        if (!action.HasModal) await ConfirmAction();
    }

    /// <summary>The fields of the action's modal form: the resource form for create/edit modals, otherwise the action's schema.</summary>
    internal static IEnumerable<Field> FormFields(Resource resource, PanelAction action) => action.Kind is "create" or "edit" && action.OpensInModal
        ? resource.Fields : action.FormSchema.Flatten().OfType<Field>();

    /// <summary>The action definitions this page offers: row actions (list, with a record), header actions and bulk actions.</summary>
    async Task<(PanelAction Action, string? Record)> FindAction(string name, string? record)
    {
        var (options, resource, route, page) = await runtime.Resolve(PanelId, PageKey);
        IEnumerable<PanelAction> candidates;
        if (route.Operation == "list")
            candidates = record is not null ? resource.RecordActionDefinitions : HeaderActionDefinitions(resource, route.Operation, page).Concat(resource.ToolbarActions.Where(a => a.IsBulk));
        else if (route.Operation is "edit" or "view")
        {
            if (record is not null && record != RecordId) throw new AuthorizationException();
            record = RecordId;
            candidates = HeaderActionDefinitions(resource, route.Operation, page);
        }
        else throw new AuthorizationException();
        var matches = candidates.SelectMany(a => a.Flatten()).Where(a => a.Name == name)
            .Select(a => PanelActions.ResolveModal(options, resource, a)).Where(a => a.Mounts).DistinctBy(a => a.Name).ToList();
        if (matches.Count != 1) throw new AuthorizationException();
        var action = matches[0];
        if (action.IsBulk && record is not null) throw new AuthorizationException();
        if (!await resource.CanRunAction(action, record)) throw new AuthorizationException();
        if (action.Kind is "import" && !await resource.CanCreate()) throw new AuthorizationException();
        return (action, record);
    }

    /// <summary>The page's header actions, plus import/export actions placed in the table toolbar (list pages).</summary>
    internal static IEnumerable<PanelAction> HeaderActionDefinitions(Resource resource, string operation, Resources.Pages.Page? page) =>
        (page?.GetHeaderActions() ?? []).Concat(operation == "list" ? resource.ToolbarActions.Where(a => !a.IsBulk && a.Kind is "import" or "export") : [])
            .DistinctBy(a => a.Name);

    /// <summary>Re-resolves and re-authorizes the mounted action (used on every request while a modal is open).</summary>
    async Task<PanelAction> AuthorizedAction(string name, string? record) => (await FindAction(name, record)).Action;

    /// <summary>The record shown in the modal (view modals and custom modal content), or null.</summary>
    public async Task<object?> MountedRecord()
    {
        if (MountedAction is null || ActionRecord is null) return null;
        try { return await (await runtime.Resolve(PanelId, PageKey)).Resource.ActionRecord(MountedAction, ActionRecord); }
        catch (Exception e) when (e is ModelNotFoundException or AuthorizationException) { return null; }
    }

    /// <summary>Submits the "Create &amp; create another" button of a create modal.</summary>
    public async Task CreateAnother()
    {
        if (ActionName is null || await AuthorizedAction(ActionName, ActionRecord) is not Actions.CreateAction) throw new AuthorizationException();
        var name = ActionName;
        if (await Confirm() is not true) return;
        await MountAction(name);
    }

    public async Task ConfirmAction() => await Confirm();

    /// <summary>Runs the mounted action. True when it completed (the modal closed), false when the modal shows errors.</summary>
    async Task<bool> Confirm()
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
                if (import.IsQueued) { await QueueTransfer(import, csv, Actions.Exports.ExportFormat.Csv); CancelAction(); return true; }
                var result = await resource.Import(import, csv, ColumnMapping);
                CancelAction();
                Status = $"Imported {result.SuccessfulRows} rows; {result.Failures.Count} failed.";
                StatusColor = result.Failures.Count == 0 ? "success" : "danger";
                if (result.Failures.Count > 0)
                {
                    var report = Actions.TabularFile.Write("failed-import", ["Row", .. csv.Headers, "Import error"],
                        result.Failures.Select(f => (IReadOnlyList<string>)new[] { f.Row.ToString() }.Concat(csv.Headers.Select(h => f.Data[h])).Append(f.Error).ToArray()), Actions.Exports.ExportFormat.Csv);
                    Download(report.Content, report.Name, report.ContentType);
                }
                return true;
            }
            catch (Exception e) when (e is FormatException or ArgumentException) { AddError("action", e.Message); return false; }
        }
        if (action is Actions.ExportAction or Actions.ExportBulkAction)
        {
            try
            {
                var format = ExportFormat switch { "csv" => Actions.Exports.ExportFormat.Csv, "xlsx" => Actions.Exports.ExportFormat.Xlsx, _ => throw new ArgumentException("Choose CSV or XLSX.") };
                if (action is Actions.ExportAction { IsQueued: true } queued) { await QueueTransfer(queued, null, format); CancelAction(); return true; }
                var file = action is Actions.ExportAction export
                    ? await resource.Export(export, ExportColumnNames, format, Search, Sort, Descending, FilterValues)
                    : await resource.ExportSelected((Actions.ExportBulkAction)action, ActionSelection, ExportColumnNames, format);
                Download(file.Content, file.Name, file.ContentType); CancelAction(); SelectedRecords.Clear(); Status = "Export ready."; return true;
            }
            catch (ArgumentException e) { AddError("action", e.Message); return false; }
        }
        if (action.Kind == "view") { CancelAction(); return true; }

        ActionOutcome outcome;
        try
        {
            if (action.Kind is "create" or "edit")
            {
                var values = Strings(ActionData);
                var input = new FormCollection(resource.Fields.Where(f => f is not (FileUpload or Repeater)).ToDictionary(f => f.Name, f => new StringValues(values.GetValueOrDefault(f.Name, ""))));
                var form = await resource.Save(action.Kind == "create" ? null : ActionRecord, input);
                if (form.Errors.Count > 0) { foreach (var (key, error) in form.Errors) AddError("ActionData." + key, error); return false; }
                outcome = new(action.DefaultSuccessTitle, action.SuccessRedirectResolver?.Invoke(null));
            }
            else
            {
                var data = await ValidatedActionData(action);
                if (data is null) return false;
                outcome = action.IsBulk ? await resource.RunBulkAction(action, ActionSelection, data) : await resource.RunAction(action, ActionRecord, data);
            }
        }
        catch (ArgumentException e) { AddError("action", e.Message); return false; }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            CancelAction();
            Status = action.FailureNotificationTitle ?? "The action could not be completed."; StatusColor = "danger";
            return true;
        }
        var deletedHere = RecordId is not null && action.Kind is "delete" or "force-delete";
        CancelAction(); SelectedRecords.Clear();
        Status = outcome.Notification ?? (deletedHere ? "Deleted" : null); StatusColor = "success";
        var redirect = SchemaViews.SafeUrl(outcome.RedirectUrl) ?? (outcome.RedirectOperation is { } operation && HasPage(options, resource, operation) ? Local(options.ResourceUrl(resource, operation, outcome.RedirectId)) : null);
        if (redirect is null && deletedHere) redirect = Local(options.ResourceUrl(resource));
        if (redirect is not null)
        {
            if (Status is not null) Flash("panel.status", Status);
            Redirect(redirect); SkipRender();
        }
        return true;
    }
    static bool HasPage(PanelOptions options, Resource resource, string operation) => options.Routes.Values.Any(r => r.ResourceType == resource.GetType() && r.Operation == operation);

    /// <summary>Validates the action's form fields; null (with errors added) when invalid.</summary>
    async Task<Dictionary<string, string>?> ValidatedActionData(PanelAction action)
    {
        var data = Strings(ActionData);
        MapFormState.Apply(action.FormSchema, data);
        var declared = new Dictionary<string, string>();
        foreach (var field in action.FormSchema.Visible(data).OfType<Field>().Where(f => !f.IsDisabled))
        {
            var value = data.GetValueOrDefault(field.Name, "");
            if (await field.ValidateAsync(value, data) is { } error) AddError("ActionData." + field.Name, error);
            declared[field.Name] = value;
        }
        return HasErrors() ? null : declared;
    }

    async Task QueueTransfer(PanelAction action, Actions.CsvData? csv, Actions.Exports.ExportFormat format)
    {
        var id = Guid.NewGuid().ToString("N");
        await TransferJob.Write(id, ".request", new TransferRequest(Auth.Id()!.ToString()!, PanelId, PageKey, TenantKey, action.Name,
            csv, new(ColumnMapping), new(ExportColumnNames), format, Search, Sort, Descending, new(FilterValues)) { Parents = new(ParentRecords) });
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
        if (request.Panel != PanelId || request.Page != PageKey || request.Tenant != TenantKey || !TransferJob.SameParents(request.Parents, ParentRecords)) throw new AuthorizationException();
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
        if (!ImportFile.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return Actions.TabularFile.ReadCsv(stream, action.MaximumRows);
        try
        {
            var sheet = Excel.TabularFile.ReadXlsx(stream, action.MaximumRows);
            return new(sheet.Headers, sheet.Rows);
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or OverflowException)
        { throw new FormatException("Upload a valid XLSX workbook.", e); }
    }
    public void CancelAction() { ActionName = null; ActionRecord = null; ActionSelection.Clear(); ActionData.Clear(); MountedAction = null; ImportFile = null; ImportHeaders.Clear(); ColumnMapping.Clear(); ImportRowCount = 0; ResetErrors(); }
}
