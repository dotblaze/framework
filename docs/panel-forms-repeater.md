# Repeater

- [Options and behavior](#options-and-behavior)

Use repeated rows for a collection with one shared schema, such as links with a label and URL.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Repeater.Make("Links").Schema(TextInput.Make("Label").Required().MaxLength(100), TextInput.Make("Url").Url().Required(), Toggle.Make("External"))
    .Columns(2).Collapsible().Cloneable().ItemLabel(row => row.GetValueOrDefault("Label")).AddActionLabel("Add link").MaxItems(5).ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-links-dark.png">
  <img src="images/panel/field-links.png" width="848" alt="Links field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Repeater.Make("Links")
    .Schema(TextInput.Make("Label").Required(), TextInput.Make("Url").Url().Required(), Toggle.Make("External"))
    .Columns(2).Collapsible().Cloneable().Reorderable()
    .ItemLabel(row => row.GetValueOrDefault("Label"))
    .AddActionLabel("Add link").MinItems(1).MaxItems(5);
```

Rows are saved as a JSON array of objects. Fields inside an item are validated per row, and errors show under the field in that row. `Unique` and `Exists` run for every row too, also in nested repeaters and builders. In a relationship repeater `Unique<T>(ignoreRecord: true)` ignores the row's own record. Rules compare with the database, not with the other submitted rows: add a unique index when duplicates matter.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
