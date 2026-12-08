using DotBlaze.Schemas;

namespace DotBlaze.Actions;
using Schema = global::DotBlaze.Schemas.Schema;
using Component = global::DotBlaze.Schemas.Component;

/// <summary>
/// A button, link or menu item that runs something: opens a page or URL, asks for confirmation, shows a form in a modal
/// and runs a handler. Prebuilt actions (CreateAction, EditAction, DeleteAction…) have a Kind the panel runs itself;
/// custom actions (<c>Action.Make("publish")</c>) run the handler given with <c>.Action(...)</c> (or <c>.Handle(...)</c>).
/// </summary>
public partial class Action
{
    public string Name { get; protected init; } = "";
    public string LabelText { get; internal set; } = "";
    /// <summary>What the panel does: custom, create, view, edit, delete, replicate, force-delete, restore, import, export,
    /// delete-bulk, force-delete-bulk, restore-bulk, export-bulk, bulk (custom bulk action) or group.</summary>
    public string Kind { get; protected init; } = "custom";
    public bool ConfirmationRequired { get; internal set; }
    public Schema FormSchema { get; private set; } = global::DotBlaze.Schemas.Schema.Make();
    /// <summary>Per-record authorization. Custom actions are denied unless authorized; for prebuilt actions this narrows the resource policy.</summary>
    public Func<object?, Task<bool>> Authorization { get; internal set; } = _ => Task.FromResult(false);
    public bool HasAuthorization { get; internal set; }
    /// <summary>The handler of a record or header action: the record (null on list headers) and the validated form data.</summary>
    public Func<object?, IReadOnlyDictionary<string, string>, Task>? Handler { get; internal set; }
    /// <summary>The handler of a bulk action: the selected, authorized records and the validated form data.</summary>
    public Func<IReadOnlyList<object>, IReadOnlyDictionary<string, string>, Task>? BulkHandler { get; internal set; }
    /// <summary>Bulk actions run on the records selected in the table and render in the table toolbar.</summary>
    public bool IsBulk { get; protected init; }
    /// <summary>The group (dropdown) the action belongs to, if any.</summary>
    public ActionGroup? Group { get; internal set; }
    /// <summary>Create, edit and view actions open their form or infolist in a modal instead of a page.</summary>
    public bool OpensInModal { get; internal set; }
    /// <summary>A modal copy, leaving shared action definitions unchanged when a panel has no matching page.</summary>
    public Action WithModal()
    {
        var copy = (Action)MemberwiseClone();
        copy.OpensInModal = true;
        return copy;
    }
    /// <summary>Fills the modal form from the record (null for header actions on list pages).</summary>
    public Func<object?, IReadOnlyDictionary<string, string>>? FormFiller { get; internal set; }

    public static Action Make(string name)
    {
        CheckName(name);
        return new() { Name = name, LabelText = Headline(name) };
    }
    internal static void CheckName(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use a lowercase action name.");
    }
    internal static string Headline(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..].Replace('-', ' ');
    protected static T BuiltIn<T>(string name, string label, string kind, bool confirm = false, string? icon = null, string? color = null, bool bulk = false) where T : Action, new()
    {
        var action = new T { Name = name, Kind = kind, ConfirmationRequired = confirm, IconName = icon, ColorName = color, IsBulk = bulk };
        action.LabelText = label;
        return action;
    }
    /// <summary>All actions in this action (itself, or a group's actions).</summary>
    public virtual IEnumerable<Action> Flatten() => [this];
    /// <summary>True when running the action needs the live component (it is not just a URL or page link).</summary>
    public bool Mounts => UrlResolver is null && !(Kind is "create" or "edit" or "view" && !OpensInModal) && Kind != "group";
    /// <summary>The default success notification title (Filament's wording).</summary>
    public string? DefaultSuccessTitle => SuccessNotificationTitle ?? Kind switch
    {
        "delete" or "delete-bulk" or "force-delete" or "force-delete-bulk" => "Deleted",
        "restore" or "restore-bulk" => "Restored",
        "replicate" => "Replicated",
        "create" => "Created",
        "edit" => "Saved",
        _ => null
    };
}


/// <summary>Filament's <c>->action(...)</c>. (C# cannot name a member of Action "Action", so these are extensions.)</summary>
public static class ActionHandlerExtensions
{
    public static T Action<T>(this T action, Func<object?, IReadOnlyDictionary<string, string>, Task> handler) where T : global::DotBlaze.Actions.Action => action.Handle(handler);
    public static T Action<T>(this T action, Func<object?, Task> handler) where T : global::DotBlaze.Actions.Action => action.Handle((record, _) => handler(record));
    public static T Action<T>(this T action, global::System.Action<object?> handler) where T : global::DotBlaze.Actions.Action => action.Handle((record, _) => { handler(record); return Task.CompletedTask; });
    public static T Action<T>(this T action, global::System.Action<object?, IReadOnlyDictionary<string, string>> handler) where T : global::DotBlaze.Actions.Action => action.Handle((record, data) => { handler(record, data); return Task.CompletedTask; });
}

/// <summary>Opens the resource's create page, or a modal with the resource form (<see cref="Modal"/>).</summary>
public sealed class CreateAction : Action
{
    public bool CanCreateAnother { get; private set; } = true;
    public static CreateAction Make() => BuiltIn<CreateAction>("create", "Create record", "create", icon: "heroicon-m-plus", color: "primary");
    /// <summary>Creates the record in a modal on the list page instead of on the create page.</summary>
    public CreateAction Modal(bool modal = true) { OpensInModal = modal; return this; }
    /// <summary>Shows the "Create &amp; create another" button in the modal (on by default).</summary>
    public CreateAction CreateAnother(bool enabled = true) { CanCreateAnother = enabled; return this; }
}
/// <summary>Opens the view page, or a modal with the record's infolist (<see cref="Modal"/>).</summary>
public sealed class ViewAction : Action
{
    public static ViewAction Make() => BuiltIn<ViewAction>("view", "View", "view", icon: "heroicon-m-eye", color: "gray");
    public ViewAction Modal(bool modal = true) { OpensInModal = modal; return this; }
}
/// <summary>Opens the edit page, or a modal with the resource form (<see cref="Modal"/>).</summary>
public sealed class EditAction : Action
{
    public static EditAction Make() => BuiltIn<EditAction>("edit", "Edit", "edit", icon: "heroicon-m-pencil-square", color: "primary");
    public EditAction Modal(bool modal = true) { OpensInModal = modal; return this; }
}
public sealed class DeleteAction : Action { public static DeleteAction Make() => BuiltIn<DeleteAction>("delete", "Delete", "delete", true, "heroicon-m-trash", "danger"); }
/// <summary>Deletes a soft-deleted (or any) record for good.</summary>
public sealed class ForceDeleteAction : Action { public static ForceDeleteAction Make() => BuiltIn<ForceDeleteAction>("force-delete", "Force delete", "force-delete", true, "heroicon-m-trash", "danger"); }
/// <summary>Restores a soft-deleted record. Visible only on trashed records.</summary>
public sealed class RestoreAction : Action { public static RestoreAction Make() => BuiltIn<RestoreAction>("restore", "Restore", "restore", true, "heroicon-m-arrow-uturn-left", "gray"); }
public sealed class DeleteBulkAction : Action { public static DeleteBulkAction Make() => BuiltIn<DeleteBulkAction>("delete-selected", "Delete selected", "delete-bulk", true, "heroicon-m-trash", "danger", bulk: true); }
public sealed class ForceDeleteBulkAction : Action { public static ForceDeleteBulkAction Make() => BuiltIn<ForceDeleteBulkAction>("force-delete-selected", "Force delete selected", "force-delete-bulk", true, "heroicon-m-trash", "danger", bulk: true); }
public sealed class RestoreBulkAction : Action { public static RestoreBulkAction Make() => BuiltIn<RestoreBulkAction>("restore-selected", "Restore selected", "restore-bulk", true, "heroicon-m-arrow-uturn-left", "gray", bulk: true); }

/// <summary>A custom action that runs on the selected table records.</summary>
public sealed class BulkAction : Action
{
    public static new BulkAction Make(string name)
    {
        CheckName(name);
        return BuiltIn<BulkAction>(name, Headline(name), "bulk", bulk: true);
    }
    /// <summary>Runs on the selected records (each one authorized with <c>Authorize</c>) inside a transaction.</summary>
    public BulkAction Action(Func<IReadOnlyList<object>, IReadOnlyDictionary<string, string>, Task> handler) { BulkHandler = handler; return this; }
    public BulkAction Action(Func<IReadOnlyList<object>, Task> handler) => Action((records, _) => handler(records));
}

/// <summary>Copies a record (except the key, timestamps and excluded attributes), saves the copy and opens its edit page.</summary>
public sealed class ReplicateAction : Action
{
    public IReadOnlyList<string> ExcludedAttributes { get; private set; } = [];
    public Func<object, IReadOnlyDictionary<string, string>, Task>? BeforeSaving { get; private set; }
    public Func<object, object, Task>? AfterSaving { get; private set; }
    public bool RedirectsToReplica { get; private set; } = true;
    public static ReplicateAction Make() => BuiltIn<ReplicateAction>("replicate", "Replicate", "replicate", true, "heroicon-m-square-2-stack", "gray");
    public ReplicateAction ExcludeAttributes(params string[] attributes) { ExcludedAttributes = attributes; return this; }
    /// <summary>Changes the copy before it is saved: (replica, form data). Without it, form fields are copied onto matching properties.</summary>
    public ReplicateAction BeforeReplicaSaved(Func<object, IReadOnlyDictionary<string, string>, Task> callback) { BeforeSaving = callback; return this; }
    public ReplicateAction BeforeReplicaSaved(global::System.Action<object, IReadOnlyDictionary<string, string>> callback) => BeforeReplicaSaved((replica, data) => { callback(replica, data); return Task.CompletedTask; });
    /// <summary>Runs after the copy is saved: (replica, original).</summary>
    public ReplicateAction AfterReplicaSaved(Func<object, object, Task> callback) { AfterSaving = callback; return this; }
    /// <summary>Stay on the current page instead of opening the replica's edit page.</summary>
    public ReplicateAction RedirectToReplica(bool redirect = true) { RedirectsToReplica = redirect; return this; }
}

/// <summary>Several actions behind one trigger, rendered as a dropdown (ellipsis icon button by default).</summary>
public class ActionGroup : Action
{
    List<Action> actions = [];
    public IReadOnlyList<Action> Actions => actions;
    public string Placement { get; private set; } = "bottom-end";
    public bool HasCustomTrigger { get; private set; }
    public static ActionGroup Make(params Action[] actions) => Make<ActionGroup>("group", "Actions", actions);
    protected static TGroup Make<TGroup>(string name, string label, Action[] actions) where TGroup : ActionGroup, new()
    {
        var group = new TGroup { Name = name, Kind = "group", IsBulk = actions.Length > 0 && actions.All(a => a.IsBulk) };
        group.LabelText = label; group.IconName = "heroicon-m-ellipsis-vertical"; group.Display = "icon-button"; group.ColorName = "gray";
        group.SetActions(actions);
        return group;
    }
    void SetActions(IEnumerable<Action> children)
    {
        actions = children.SelectMany(a => a is ActionGroup nested ? nested.Actions : [a]).ToList();
        foreach (var action in actions) action.Group = this;
    }
    /// <summary>A copy of the group with only the given actions (for per-record authorization).</summary>
    public ActionGroup WithActions(IEnumerable<Action> visible)
    {
        var copy = (ActionGroup)MemberwiseClone();
        copy.actions = visible.ToList();
        return copy;
    }
    public override IEnumerable<Action> Flatten() => actions;
    /// <summary>Dropdown placement: bottom-start, bottom-end, top-start or top-end.</summary>
    public ActionGroup DropdownPlacement(string placement)
    {
        if (placement is not ("bottom-start" or "bottom-end" or "top-start" or "top-end")) throw new ArgumentException("Use bottom-start, bottom-end, top-start or top-end.", nameof(placement));
        Placement = placement; return this;
    }
    /// <summary>Marks the trigger as customized (label shown), e.g. after .Button() or .Label().</summary>
    internal void Customized() => HasCustomTrigger = true;
}

/// <summary>Bulk actions behind a "Bulk actions" dropdown in the table toolbar.</summary>
public sealed class BulkActionGroup : ActionGroup
{
    public static new BulkActionGroup Make(params Action[] actions)
    {
        var group = Make<BulkActionGroup>("bulk-actions", "Bulk actions", actions);
        group.IconName = "heroicon-m-chevron-down"; group.IconPosition = "after"; group.Display = "button"; group.DropdownPlacement("bottom-start");
        return group;
    }
}
