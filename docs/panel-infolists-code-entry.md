# Code entry

- [Options and behavior](#options-and-behavior)

Present code or structured text in a read-only block.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
CodeEntry.Make("Payload").Language("json").Copyable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-code-dark.png">
  <img src="images/panel/entry-code.png" width="412" alt="Payload entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
CodeEntry.Make("Payload").Language("json").Copyable().MaxHeight("20rem")   // JSON is pretty-printed; objects are serialized
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
