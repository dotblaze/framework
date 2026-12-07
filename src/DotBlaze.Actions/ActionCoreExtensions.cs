namespace DotBlaze;

// In the DotBlaze namespace (imported by every app) so `.Label()`, `.Authorize()`, `.Schema()`… chain on any action type.
/// <summary>Core fluent options of actions; each returns the action's own type.</summary>
public static class ActionCoreExtensions
{
    public static T Label<T>(this T action, string label) where T : global::DotBlaze.Actions.Action { action.LabelText = label; return action; }
    public static T RequiresConfirmation<T>(this T action, bool required = true) where T : global::DotBlaze.Actions.Action { action.ConfirmationRequired = required; return action; }
    /// <summary>The fields of the action's modal form.</summary>
    public static T Schema<T>(this T action, params global::DotBlaze.Schemas.Component[] components) where T : global::DotBlaze.Actions.Action { action.FormSchema.Components(components); return action; }
    /// <summary>Filament's <c>form()</c>: the fields of the action's modal form.</summary>
    public static T Form<T>(this T action, params global::DotBlaze.Schemas.Component[] components) where T : global::DotBlaze.Actions.Action => action.Schema(components);
    /// <summary>Default values of the modal form, from the record (null when there is none).</summary>
    public static T FillForm<T>(this T action, Func<object?, IReadOnlyDictionary<string, string>> fill) where T : global::DotBlaze.Actions.Action { action.FormFiller = fill; return action; }
    public static T Authorize<T>(this T action, Func<object?, Task<bool>> authorize) where T : global::DotBlaze.Actions.Action { action.Authorization = authorize; action.HasAuthorization = true; return action; }
    public static T Authorize<T>(this T action, Func<object?, bool> authorize) where T : global::DotBlaze.Actions.Action => action.Authorize(record => Task.FromResult(authorize(record)));
    public static T Authorize<T>(this T action, bool allowed) where T : global::DotBlaze.Actions.Action => action.Authorize(_ => Task.FromResult(allowed));
    public static T Handle<T>(this T action, Func<object?, IReadOnlyDictionary<string, string>, Task> handler) where T : global::DotBlaze.Actions.Action { action.Handler = handler; return action; }
}
