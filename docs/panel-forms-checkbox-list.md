# Checkbox list

- [Options and behavior](#options-and-behavior)

Let the reader choose several options at once. Give each option a stable key and use the same keys for descriptions.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
CheckboxList.Make("Features").Options(new Dictionary<string, string> { ["api"] = "API access", ["sso"] = "Single sign-on", ["audit"] = "Audit log", ["export"] = "Exports", ["webhooks"] = "Webhooks", ["support"] = "Priority support" })
    .Columns(3).Searchable().BulkToggleable().ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-features-dark.png">
  <img src="images/panel/field-features.png" width="848" alt="Features field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
var features = new Dictionary<string, string> { ["api"] = "API access", ["sso"] = "Single sign-on" };
var descriptions = new Dictionary<string, string> { ["sso"] = "Use a shared identity provider." };

CheckboxList.Make("Features")
    .Options(features).Descriptions(descriptions)
    .Columns(3).Searchable().BulkToggleable().MinItems(1);
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
