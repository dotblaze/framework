using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Live;

[LiveName("panel::resource-page")]
public sealed partial class ResourcePageComponent(PanelRuntime runtime) : PanelFormComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string PageKey { get; set; } = "";
    [Locked] public string? RecordId { get; set; }
    [Locked] public string? TenantKey { get; set; }
    [Locked] public Dictionary<string, string> ParentRecords { get; set; } = [];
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
    public override string View => "/Views/Panel/Live.blade.html";

    public override async Task Mount()
    {
        runtime.SetParents(ParentRecords);
        await runtime.Initialize(PanelId, TenantKey);
        Model = await runtime.Build(PanelId, PageKey, RecordId, Search, Sort, Descending, PageNumber, FilterValues);
        if (Model.Form is { } form) Fill(form, Model.Resource!);
        if (Model.Mode == "list") Transfers = await TransferJob.ForCurrentUser(PanelId, PageKey, TenantKey, ParentRecords);
        foreach (var filter in Model.Resource!.Filters) FilterValues.TryAdd(filter.Name, "");
    }
    public override async Task Hydrate() { runtime.SetParents(ParentRecords); await runtime.Initialize(PanelId, TenantKey); await runtime.Resolve(PanelId, PageKey); }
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
        if (Model.Mode == "list") await ReadViews();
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
        MapFormState.Apply(resource.FormSchema, state);
        Data = ToState(state, resource.Fields);
        ResetErrors("Data." + name);
        if (field.Validate(state.GetValueOrDefault(name, ""), state) is { } error) AddError("Data." + name, error);
        // Re-check fields that already show an error: cross-field rules (confirmed, same, required_with, after) may pass now.
        foreach (var other in resource.Fields)
            if (other != field && HasError("Data." + other.Name))
            {
                ResetErrors("Data." + other.Name);
                if (other.Validate(state.GetValueOrDefault(other.Name, ""), state) is { } otherError) AddError("Data." + other.Name, otherError);
            }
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
