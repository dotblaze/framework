# Key-value

- [Options and behavior](#options-and-behavior)

Edit a dictionary of named properties. You can restrict changes to keys when the application defines the allowed structure.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
KeyValue.Make("Meta").KeyLabel("Property").ValueLabel("Value").Reorderable().ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-meta-dark.png">
  <img src="images/panel/field-meta.png" width="848" alt="Meta field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
KeyValue.Make("Meta").KeyLabel("Property").ValueLabel("Value").AddActionLabel("Add property").Reorderable();
KeyValue.Make("Headers").EditableKeys(false).Addable(false).Deletable(false);
```

A key-value field stores a JSON object.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
