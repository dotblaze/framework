using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel;

/// <summary>What happened after an action ran: a redirect (operation + record of this resource, or a URL) and a notification.</summary>
public sealed record ActionOutcome(string? Notification = null, string? RedirectUrl = null, string? RedirectOperation = null, string? RedirectId = null);

/// <summary>The model of an action modal's custom content view (<c>.ModalContent("/Views/...")</c>).</summary>
public sealed record ActionModalView(PanelAction Action, object? Record, Live.ResourcePageComponent Component)
{
    public PanelView Page => Component.Model;
}

// Action resolution and execution shared by the resource pages (implemented by Resources.Resource<T>).
public abstract partial class Resource
{
    /// <summary>The table's record actions as defined (groups included).</summary>
    internal abstract IReadOnlyList<PanelAction> RecordActionDefinitions { get; }
    /// <summary>Whether the action may run for the record (by id), or without a record (header and bulk actions) when id is null.</summary>
    internal abstract Task<bool> CanRunAction(PanelAction action, string? id);
    /// <summary>The actions (groups narrowed to their allowed actions) the user may run for the record.</summary>
    internal abstract Task<IReadOnlyList<PanelAction>> AllowedActions(IEnumerable<PanelAction> actions, object? record);
    /// <summary>The allowed actions for a record id (or none).</summary>
    internal abstract Task<IReadOnlyList<PanelAction>> AllowedActionsFor(IEnumerable<PanelAction> actions, string? id);
    internal abstract Task<ActionOutcome> RunAction(PanelAction action, string? id, IReadOnlyDictionary<string, string> data);
    internal abstract Task<ActionOutcome> RunBulkAction(PanelAction action, IReadOnlyList<string> ids, IReadOnlyDictionary<string, string> data);
    internal abstract Task<Actions.Exports.ExportFile> ExportSelected(Actions.ExportBulkAction action, IReadOnlyList<string> ids, IReadOnlyList<string> columns, Actions.Exports.ExportFormat format);
    internal abstract IReadOnlyList<Actions.Exports.ExportColumn> ExportColumns(Type? exporter);
    /// <summary>Form values of a record for a modal (view or edit), after authorization.</summary>
    internal abstract Task<ResourceForm> RecordForm(string id, bool write);
    /// <summary>The record for a modal view, or null when it cannot be shown.</summary>
    internal abstract Task<object?> ActionRecord(PanelAction action, string id);
    /// <summary>True when the model uses soft deletes (ISoftDeletes).</summary>
    public abstract bool SoftDeletes { get; }
}
