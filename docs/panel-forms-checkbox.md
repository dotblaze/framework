# Checkbox

- [Options and behavior](#options-and-behavior)

Use a checkbox for a boolean field. Use `Accepted()` for a consent checkbox that must be checked before saving.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Checkbox.Make("IsFeatured").Label("Featured");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-isfeatured-dark.png">
  <img src="images/panel/field-isfeatured.png" width="412" alt="IsFeatured field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Checkbox.Make("IsFeatured").Label("Featured");
Checkbox.Make("Terms").Accepted();
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
