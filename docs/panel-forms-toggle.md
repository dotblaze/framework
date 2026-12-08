# Toggle

- [Options and behavior](#options-and-behavior)

Render a boolean as a switch. Set the on and off colors or icons to distinguish the states.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Toggle.Make("IsActive").Label("Active").OnColor("success").OffColor("danger").OnIcon("m-check").OffIcon("m-x-mark");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-isactive-dark.png">
  <img src="images/panel/field-isactive.png" width="412" alt="IsActive field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Toggle.Make("IsActive").Label("Active")
    .OnColor("success").OffColor("danger")
    .OnIcon("m-check").OffIcon("m-x-mark");
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
