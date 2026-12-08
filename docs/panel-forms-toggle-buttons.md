# Toggle buttons

- [Options and behavior](#options-and-behavior)

Present a short set of choices as adjacent buttons. Use `Multiple()` for a field that accepts several values.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
ToggleButtons.Make("Status").Options(new Dictionary<string, string> { ["draft"] = "Draft", ["review"] = "In review", ["published"] = "Published" })
    .Colors(new Dictionary<string, string> { ["draft"] = "gray", ["review"] = "warning", ["published"] = "success" })
    .Icons(new Dictionary<string, string> { ["draft"] = "o-pencil", ["review"] = "o-eye", ["published"] = "o-check-circle" }).Grouped();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-status-dark.png">
  <img src="images/panel/field-status.png" width="412" alt="Status field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
var statuses = new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" };
var channels = new Dictionary<string, string> { ["web"] = "Web", ["email"] = "Email" };

ToggleButtons.Make("Status").Options(statuses)
    .Colors(new Dictionary<string, string> { ["draft"] = "gray", ["published"] = "success" })
    .Icons(new Dictionary<string, string> { ["draft"] = "o-pencil", ["published"] = "o-check-circle" })
    .Grouped();
ToggleButtons.Make("Channels").Multiple().Inline().Options(channels);
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
