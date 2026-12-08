# Standalone forms

Start with [standalone setup](components.md). Declare forms in the explicit `IHasComponents.DefineComponents(ComponentHost host)` method:

```csharp
host.Form("profile", Schema.Make().Components(
    TextInput.Make("Name").Required().MaxLength(100)),
    () => Task.FromResult<IReadOnlyDictionary<string, string>>(
        new Dictionary<string, string> { ["Name"] = Auth.User<User>()!.Name }));
```

Use the alias `using Schema = DotBlaze.Schemas.Schema;` to distinguish it from the database schema facade.

```html
<form live:submit="Save">
    {{ await ComponentViews.Form(Html, Model, "profile") }}
    <button type="submit" class="fi-btn">Save</button>
</form>
```

## Fill and validate

`await ComponentHost.For(this).Fill("profile", values)` replaces that form's state, resets its original/upload state and clears its field errors. Omitting `values` runs the configured fill callback or field defaults.

`await ComponentHost.For(this).GetState("profile")` validates visible, enabled fields using their existing asynchronous rules, and returns only dehydrated fields. Values use the existing field string format (booleans as `"true"`/`"false"`, list/object fields as JSON). Use each field's `ConvertValue` or explicitly map validated values to application properties. It never mass-assigns arbitrary browser keys.

State is under `Components.Forms.profile`. Named forms and separate Live instances do not share state. Disabled/read-only/hidden fields cannot be changed by browser updates. Explicitly authorize your Save action before reading or persisting protected data.

## Uploads

For forms containing `FileUpload`, use `SaveForm` to store pending files and persist together:

```csharp
await Gate.Authorize("update", record);
await ComponentHost.For(this).SaveForm("profile", async values =>
{
    record.Name = values["Name"];
    record.AvatarPath = values["AvatarPath"];
    await record.Save();
});
```

Declared file size/type/image rules and retained-path ownership are checked before storage. New files are deleted if persistence throws. Existing files are not deleted implicitly. Fill existing file paths from an authorized server-loaded record, never from query-string data. `GetState` alone does not store pending uploads.

## Repeaters and builders

Use existing `Repeater`/`Builder` schemas. Structural add/delete/clone/move operations validate declared capabilities and item limits on the server; nested rows are independently bound and assembled back into field JSON for validation. See the [notes example](../samples/SampleApp/app/Live/StandaloneNotes.cs).

Relationship persistence still belongs to resource integration or an explicit application handler; a standalone form does not automatically save related records. Uploads inside item rows follow the existing field limitations. Action modal forms use the same upload/item lifecycle.

For record-aware rules such as unique/ignoreRecord, pass a `record:` callback when declaring the form; it must reload and authorize the record on the server. This populates the shared `FormContext` during validation.
