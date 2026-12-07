using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Live;

// Action modals and their execution (mount, confirm, cancel, import/export transfers).
public sealed partial class ResourcePageComponent
{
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
                if (await field.ValidateAsync(value, data) is { } error) AddError("ActionData." + field.Name, error);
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
}
