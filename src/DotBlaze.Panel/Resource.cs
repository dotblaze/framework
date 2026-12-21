using DotBlaze.Forms.Components;
using DotBlaze.Schemas;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using Microsoft.AspNetCore.Http;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel;
using Schema = global::DotBlaze.Schemas.Schema;

public enum FieldKind { Text, Textarea, Select }
public sealed record ResourceRow(string Id, IReadOnlyList<string> Cells, IReadOnlyList<PanelAction> Actions)
{
    /// <summary>The model instance for the row, used by column views.</summary>
    public object? Record { get; init; }
}
public sealed record ResourcePage(IReadOnlyList<ResourceRow> Rows, int Total, int Page, int LastPage);
public sealed record ResourceForm(string? Id, IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string> Errors);
public sealed record ResourceEntry(string Label, string Value, bool Badge);

public abstract partial class Resource
{
    public abstract string Slug { get; }
    public abstract string Label { get; }
    /// <summary>The singular name of one record, used in page titles such as "Edit Post". Defaults to Label without a plural "s".</summary>
    public virtual string ModelLabel => Label.Length > 3 && Label.EndsWith('s') && !Label.EndsWith("ss") ? Label[..^1] : Label;
    public virtual string? NavigationGroup => null;
    public virtual int NavigationSort => 0;
    public abstract Schema FormSchema { get; }
    public abstract IReadOnlyList<Field> Fields { get; }
    public abstract IReadOnlyList<Column> Columns { get; }
    public abstract IReadOnlyList<BaseFilter> Filters { get; }
    public abstract IReadOnlyList<PanelAction> ToolbarActions { get; }
    public virtual Task<bool> CanView() => Task.FromResult(false);
    public virtual Task<bool> CanCreate() => Task.FromResult(false);
    public abstract IReadOnlyDictionary<string, Resources.Pages.PageRegistration> GetPages();
    public virtual IReadOnlyList<Type> GetRelations() => [];
    internal abstract Task<object> Owner(string id, bool write);
    internal abstract Task<ResourcePage> List(string search, string sort, bool descending, int page, IReadOnlyDictionary<string, string> filters);
    internal abstract Task<ResourceForm> NewForm();
    internal abstract Task<ResourceForm> Edit(string id);
    internal abstract Task<ResourceForm> Save(string? id, IFormCollection input, Resources.Pages.Page? page = null, IReadOnlyDictionary<string, LiveFile?>? uploads = null, IReadOnlyDictionary<string, List<LiveFile>>? multipleUploads = null);
    /// <summary>Finds the record for a delete, which one of <paramref name="actions"/> must offer (visible, allowed by the policy and by its own Authorize).</summary>
    internal abstract Task<ResourceForm> ConfirmDelete(string id, IEnumerable<PanelAction> actions);
    internal abstract Task Delete(string id, IEnumerable<PanelAction> actions);
    /// <summary>Whether one of the table's record actions of this kind may run on the record.</summary>
    internal abstract Task<bool> OffersRecordAction(string kind, string id);
    internal abstract Task DeleteSelected(IReadOnlyList<string> ids);
    internal abstract Task<IReadOnlyList<ResourceEntry>> ViewRecord(string id);
    /// <summary>The record shown on a view page, after authorization.</summary>
    internal abstract Task<object> ViewedRecord(string id);
    /// <summary>The infolist schema of the view page.</summary>
    public abstract Schema InfolistSchema { get; }
    internal abstract Task<PanelAction> ResolveAction(string name, string id);
    internal abstract Task ExecuteAction(string name, string id, IReadOnlyDictionary<string, string> data);
    internal abstract IReadOnlyList<Actions.Imports.ImportColumn> ImportColumns(Actions.ImportAction action);
    internal abstract IReadOnlyList<Actions.Exports.ExportColumn> ExportColumns(Actions.ExportAction action);
    internal abstract Task<Actions.Imports.ImportResult> Import(Actions.ImportAction action, Actions.CsvData data, IReadOnlyDictionary<string, string> mapping);
    internal abstract Task<Actions.Exports.ExportFile> Export(Actions.ExportAction action, IReadOnlyList<string> columns, Actions.Exports.ExportFormat format,
        string search, string sort, bool descending, IReadOnlyDictionary<string, string> filters);
}

/// <summary>Compatibility for the original constructor-based resource API.</summary>
public abstract class Resource<T> : Resources.Resource<T> where T : Model<T>, new()
{
    public override Task<bool> CanView() => Task.FromResult(false);
    public override Task<bool> CanCreate() => Task.FromResult(false);
    protected override Task<bool> CanEdit(T record) => Task.FromResult(false);
    protected override Task<bool> CanDelete(T record) => Task.FromResult(false);
}
