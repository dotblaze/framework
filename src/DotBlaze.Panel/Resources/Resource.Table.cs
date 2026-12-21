using System.Linq.Expressions;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Grouping;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources;

// The list page table: querying (or custom records), groups, summaries, inline editing and per-record action authorization.
public abstract partial class Resource<T>
{
    public sealed override ITable TableDefinition => Definition;

    internal sealed override Task<ResourcePage> List(string search, string sort, bool descending, int page, IReadOnlyDictionary<string, string> filters)
    {
        var extras = TableRequest.Current();
        return ListTable(new TableState
        {
            Search = search, Sort = sort, Descending = descending, Page = page, Filters = filters,
            PerPage = extras.PerPage ?? "", Group = extras.Group ?? "", GroupDescending = extras.GroupDescending,
            ColumnSearches = extras.ColumnSearches?.Where(s => s.Value.Length > 0).ToDictionary() ?? new Dictionary<string, string>()
        });
    }

    internal Task<ResourcePage> ListTable(TableState state) => TableQuery<T>.Read(Definition, state,
        () => Search(ScopedQuery(), state.Search.Trim()), RecordKeyNames, Id,
        record => AllowedActions(Definition.RecordActionDefinitions, record));

    Task<bool> Allowed(PanelAction action, T record) => action.Kind switch
    {
        "view" => CanViewRecord(record), "edit" => CanEdit(record), "delete" => CanDelete(record),
        "custom" => action.Authorization(record), _ => Task.FromResult(false)
    };

    /// <summary>
    /// Saves an inline-edited cell: the column must be a declared, visible, enabled editable column and the user must be
    /// allowed to edit the record; the value must pass the column's rules. Returns an error message, or null when saved.
    /// </summary>
    internal sealed override async Task<string?> UpdateColumnState(string id, string columnName, string value)
    {
        if (Definition.RecordSource is not null) throw new AuthorizationException();
        var column = Definition.ColumnDefinitions.OfType<EditableColumn>().SingleOrDefault(c => c.Name == columnName && !c.IsHidden) ?? throw new AuthorizationException();
        var record = await Find(id);
        if (!await CanEdit(record) || column.IsDisabledFor(record)) throw new AuthorizationException();
        value = column.Normalize(value ?? "");
        if (column.Validate(value) is { } error) return error;
        object? state;
        if (column.UpdateStateCallback is null)
        {
            var path = PropertyPath.Resolve(typeof(T), column.Name);
            if (path.Length != 1 || path[0].SetMethod?.IsPublic != true) throw new InvalidOperationException($"Editable column '{column.Name}' needs a writable model property, or UpdateStateUsing().");
            try { state = PropertyPath.Convert(value, path[0].PropertyType); }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentException) { return "The value is invalid."; }
            if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, state);
            path[0].SetValue(record, state);
            AssignParent(record);
            await record.Save();
        }
        else
        {
            state = value;
            if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, state);
            await column.UpdateStateCallback(record, state);
        }
        if (column.AfterStateUpdatedCallback is not null) await column.AfterStateUpdatedCallback(record, state);
        return null;
    }

    /// <summary>Runs an empty state action; returns the URL to go to (create actions), or null.</summary>
    internal sealed override async Task<string?> RunEmptyStateAction(string name)
    {
        var action = Definition.EmptyStateActionDefinitions.SingleOrDefault(a => a.Name == name) ?? throw new AuthorizationException();
        if (action.Kind == "create") return await CanCreate() ? "create" : throw new AuthorizationException();
        if (action.Kind != "custom" || action.Handler is null) throw new AuthorizationException();
        if (!(action.HasAuthorization ? await action.Authorization(null) : await CanCreate())) throw new AuthorizationException();
        await DB.Connection(Connection).Transaction(() => action.Handler(null, new Dictionary<string, string>()));
        return null;
    }
}
