# Standalone actions

Use [standalone setup](components.md), then register existing `DotBlaze.Actions.Action` definitions:

```csharp
host.Action(DotBlaze.Actions.Action.Make("publish")
    .Label("Publish")
    .RequiresConfirmation()
    .Authorize(_ => Auth.Check())
    .Handle(async (_, data) =>
    {
        await Gate.Authorize("update", post);
        // Apply your operation to the authorized record.
    }));
```

```html
{{ await ComponentViews.Action(Model, "publish") }}
{{ await ComponentViews.Modals(Html, Model) }}
```

Render the modal outlet once inside the owning Live component, **outside any surrounding form**. Action definitions remain on the server, and authorization is checked when mounting and again on confirmation. Custom actions deny access unless explicitly authorized.

`.Form(...)` and `.FillForm(...)` configure a validated modal form. The handler receives validated/dehydrated values, not the raw state dictionary. `.Url(...)` renders a link; label, icon, color, size and display use the shared action renderer.

Table record actions receive records reloaded through the table's declared query and authorization callback. Bulk actions resolve and authorize every selected record before running the handler. Forged record IDs, action names and mounted-action state are rejected.

Built-in resource operations do not implicitly create/edit/delete a model outside a Resource. Supply an explicit handler and authorization; resource routing, relationships and queued import/export orchestration remain in Panel integration. Modal forms support file uploads and nested repeaters/builders through the same validated form lifecycle as named forms. New files are cleaned up if the handler fails; existing files are not deleted implicitly.

See [SampleApp's rename and clear-note actions](../samples/SampleApp/app/Live/StandaloneComponents.cs).

Actions may be grouped using `ActionGroup.Make(...)`. Unauthorized or hidden children are omitted from the dropdown. Custom modal content/footer Blade views receive `ComponentModalView` (Action, Schema, Owner, Record). Modal size, slide-over and submit/cancel labels reuse existing action options. See [the advanced modal example](../samples/SampleApp/app/Live/StandaloneAdvanced.cs).
