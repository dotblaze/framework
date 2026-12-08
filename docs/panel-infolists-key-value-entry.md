# Key-value entry

- [Options and behavior](#options-and-behavior)

Show the keys and values of a dictionary together.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
KeyValueEntry.Make("Settings").KeyLabel("Setting");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-key-value-dark.png">
  <img src="images/panel/entry-key-value.png" width="412" alt="Settings entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
KeyValueEntry.Make("Settings").KeyLabel("Setting").ValueLabel("Value")   // a dictionary or a JSON object
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
