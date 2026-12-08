# Replicate action

Copy a record and let the user choose values that must differ on the replica. By default the action requires both permission to view the original and permission to create.

```csharp
ReplicateAction.Make()
    .ExcludeAttributes("Slug", "PublishedAt")
    .Schema(TextInput.Make("Title").Required())
    .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title + " (copy)" })
    .BeforeReplicaSaved((replica, data) => ((Post)replica).Title = data["Title"])   // default: form fields copied onto properties
    .AfterReplicaSaved(async (replica, original) => { /* copy relations */ })
    .RedirectToReplica(false);                                                      // or .SuccessRedirectUrl(replica => ...)
```

Register the configured action in `RecordActions(...)`. Exclude unique values such as slugs, and assign replacements before saving the replica. The key and timestamps are excluded automatically.

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
