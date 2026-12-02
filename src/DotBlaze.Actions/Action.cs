using DotBlaze.Schemas;

namespace DotBlaze.Actions;
using Schema = global::DotBlaze.Schemas.Schema;
using Component = global::DotBlaze.Schemas.Component;

public class Action
{
    public string Name { get; protected init; } = "";
    public string LabelText { get; private set; } = "";
    public string Kind { get; protected init; } = "custom";
    public bool ConfirmationRequired { get; protected set; }
    public Schema FormSchema { get; private set; } = global::DotBlaze.Schemas.Schema.Make();
    public Func<object?, Task<bool>> Authorization { get; private set; } = _ => Task.FromResult(false);
    public bool HasAuthorization { get; private set; }
    public Func<object?, IReadOnlyDictionary<string, string>, Task>? Handler { get; private set; }
    public static Action Make(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use a lowercase action name.");
        return new() { Name = name, LabelText = name };
    }
    public Action Label(string label) { LabelText = label; return this; }
    public Action RequiresConfirmation(bool required = true) { ConfirmationRequired = required; return this; }
    public Action Schema(params Component[] components) { FormSchema.Components(components); return this; }
    public Action Authorize(Func<object?, Task<bool>> authorize) { Authorization = authorize; HasAuthorization = true; return this; }
    public Action Handle(Func<object?, IReadOnlyDictionary<string, string>, Task> handler) { Handler = handler; return this; }
    protected static T BuiltIn<T>(string name, string label, string kind, bool confirm = false) where T : Action, new()
    {
        var action = new T { Name = name, Kind = kind, ConfirmationRequired = confirm };
        action.Label(label);
        return action;
    }
}

public sealed class CreateAction : Action { public static CreateAction Make() => BuiltIn<CreateAction>("create", "Create record", "create"); }
public sealed class ViewAction : Action { public static ViewAction Make() => BuiltIn<ViewAction>("view", "View", "view"); }
public sealed class EditAction : Action { public static EditAction Make() => BuiltIn<EditAction>("edit", "Edit", "edit"); }
public sealed class DeleteAction : Action { public static DeleteAction Make() => BuiltIn<DeleteAction>("delete", "Delete", "delete", true); }
public sealed class DeleteBulkAction : Action { public static DeleteBulkAction Make() => BuiltIn<DeleteBulkAction>("delete-selected", "Delete selected", "delete-bulk", true); }
public sealed class BulkActionGroup
{
    public required IReadOnlyList<Action> Actions { get; init; }
    public static BulkActionGroup Make(params Action[] actions) => new() { Actions = actions };
}
